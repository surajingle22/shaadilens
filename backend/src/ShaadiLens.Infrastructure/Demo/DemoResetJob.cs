using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ShaadiLens.Application.Demo;
using ShaadiLens.Application.Guests;
using ShaadiLens.Application.Photos;
using ShaadiLens.Application.Sharing;
using ShaadiLens.Application.Uploads;
using ShaadiLens.Domain.Entities;
using ShaadiLens.Domain.Enums;
using ShaadiLens.Infrastructure.Persistence;

namespace ShaadiLens.Infrastructure.Demo;

/// <summary>
/// Keeps the public demo event (DEMO_EVENT_ID) equal to its seed: the royalty-free photos in the seed folder
/// (/data/demo-seed; a sub-folder named like a collection puts its photos there).
///
///   SeedAsync   (on every start)  imports seed photos that are missing, makes sure a Guest and a Full link exist.
///                                 Adds only — never deletes.
///   ResetAsync  (nightly)         SeedAsync + removes every photo that isn't a seed photo and every guest who
///                                 registered through the demo links (their selfies, matches and reels too).
///
/// It only ever touches the ONE configured demo event, and refuses to run when
///   - the demo isn't configured, or the event doesn't exist,
///   - the seed folder has no photos (so a missing mount can't empty the demo), or
///   - the event has more than Demo:MaxPhotos photos (a wrong DEMO_EVENT_ID can never wipe a real gallery).
/// </summary>
public sealed class DemoResetJob(
    AppDbContext db,
    UploadService uploads,
    PhotoService photos,
    GuestAdminService guests,
    ShareLinkService links,
    IOptions<DemoOptions> options,
    ILogger<DemoResetJob> log)
{
    public const string RecurringJobId = "demo-reset";
    private static readonly HashSet<string> PhotoExtensions = [.. UploadOptions.AllowedExtensions];

    private readonly DemoOptions _opts = options.Value;

    [Queue("default")]
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    public Task SeedAsync(CancellationToken ct) => RunAsync(reset: false, ct);

    [Queue("default")]
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    public Task ResetAsync(CancellationToken ct) => RunAsync(reset: true, ct);

    /// <returns>What happened (for logs and tests).</returns>
    public async Task<DemoResetResult> RunAsync(bool reset, CancellationToken ct)
    {
        if (!_opts.Enabled || _opts.EventId is not { } eventId)
            return DemoResetResult.Skipped("demo not configured");

        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct);
        if (ev is null)
        {
            log.LogWarning("Demo event {EventId} does not exist; nothing to do", eventId);
            return DemoResetResult.Skipped("demo event not found");
        }

        var seedFiles = SeedFiles();
        if (seedFiles.Count == 0)
        {
            log.LogWarning("Demo seed folder {Folder} has no photos; leaving demo event {EventId} unchanged", _opts.SeedFolder, eventId);
            return DemoResetResult.Skipped("no seed photos");
        }

        var photoCount = await db.Photos.CountAsync(p => p.EventId == eventId, ct);
        if (photoCount > _opts.MaxPhotos)
        {
            // Not a demo. Most likely DEMO_EVENT_ID points at a real event: refuse, loudly.
            log.LogError("Refusing to reset event {EventId} ({Name}): it has {Count} photos, more than Demo:MaxPhotos={Max}. " +
                         "Check DEMO_EVENT_ID.", eventId, ev.Name, photoCount, _opts.MaxPhotos);
            return DemoResetResult.Skipped("too many photos for a demo event");
        }

        // 1. Seed photos: import the missing ones. Identical bytes are recognised by hash ("duplicate"), so
        //    running this again only collects the ids.
        var collections = await db.Collections.AsNoTracking().Where(c => c.EventId == eventId)
            .OrderBy(c => c.SortOrder).ToListAsync(ct);
        if (collections.Count == 0)
        {
            log.LogWarning("Demo event {EventId} has no collections; nothing to import into", eventId);
            return DemoResetResult.Skipped("no collections");
        }
        var seedIds = new HashSet<Guid>();
        var imported = 0;
        foreach (var file in seedFiles)
        {
            var (id, created) = await ImportAsync(eventId, CollectionFor(file, collections), file, ct);
            seedIds.Add(id);
            if (created) imported++;
        }

        var removedPhotos = 0;
        var removedGuests = 0;
        if (reset)
        {
            // 2. Photos that are not part of the seed (e.g. an older seed) → removed with their files.
            var extra = await db.Photos.Where(p => p.EventId == eventId && !seedIds.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct);
            foreach (var id in extra) await photos.DeleteAsync(id, ct);
            removedPhotos = extra.Count;

            // 3. Visitors who tried the demo guest link: their selfies, matches and reels go with them.
            var guestIds = await db.Guests.Where(g => g.EventId == eventId).Select(g => g.Id).ToListAsync(ct);
            foreach (var id in guestIds) await guests.DeleteAsync(id, ct);
            removedGuests = guestIds.Count;

            // 4. Unfinished uploads.
            await db.UploadSessions.Where(s => s.EventId == eventId && s.PhotoId == null).ExecuteDeleteAsync(ct);
        }

        // 5. A Guest link (selfie → "your photos") and a Full link (whole gallery) for visitors to try.
        //    No registration form: the demo never asks visitors for a phone number or email.
        await EnsureLinkAsync(eventId, ShareLinkType.Guest, "Demo — find your photos", ct);
        await EnsureLinkAsync(eventId, ShareLinkType.Full, "Demo — whole gallery", ct);

        var result = new DemoResetResult(true, null, seedFiles.Count, imported, removedPhotos, removedGuests);
        log.LogInformation("Demo {Mode} for event {EventId}: {Seed} seed photos ({Imported} imported), {Photos} other photos and {Guests} guests removed",
            reset ? "reset" : "seed", eventId, result.SeedPhotos, result.Imported, result.RemovedPhotos, result.RemovedGuests);
        return result;
    }

    private List<string> SeedFiles()
    {
        if (!Directory.Exists(_opts.SeedFolder)) return [];
        return Directory.EnumerateFiles(_opts.SeedFolder, "*", SearchOption.AllDirectories)
            .Where(f => PhotoExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f => !Path.GetFileName(f).StartsWith('.'))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>demo-seed/Haldi/x.jpg → collection "Haldi"; files in the top folder → the first collection.</summary>
    private Collection CollectionFor(string file, List<Collection> collections)
    {
        var folder = Path.GetFileName(Path.GetDirectoryName(file));
        var isTop = string.Equals(Path.GetFullPath(Path.GetDirectoryName(file)!).TrimEnd('/', '\\'),
            Path.GetFullPath(_opts.SeedFolder).TrimEnd('/', '\\'), StringComparison.Ordinal);
        return (isTop ? null : collections.FirstOrDefault(c => string.Equals(c.Name, folder, StringComparison.OrdinalIgnoreCase)))
               ?? collections[0];
    }

    /// <summary>Same path as a browser upload (chunked, hashed, de-duplicated, then the normal processing pipeline).</summary>
    private async Task<(Guid PhotoId, bool Created)> ImportAsync(Guid eventId, Collection collection, string file, CancellationToken ct)
    {
        var size = new FileInfo(file).Length;
        var init = await uploads.InitAsync(eventId, new InitUploadRequest(collection.Id, Path.GetFileName(file), size), ct);
        await using (var input = File.OpenRead(file))
        {
            var buffer = new byte[init.ChunkSize];
            for (var i = 0; i < init.TotalChunks; i++)
            {
                var read = await input.ReadAtLeastAsync(buffer, (int)Math.Min(init.ChunkSize, size - (long)i * init.ChunkSize), throwOnEndOfStream: true, ct);
                await using var chunk = new MemoryStream(buffer, 0, read, writable: false);
                await uploads.PutChunkAsync(init.UploadId, i, chunk, ct);
            }
        }
        var done = await uploads.CompleteAsync(init.UploadId, ct);
        return (done.PhotoId, done.Status == "created");
    }

    private async Task EnsureLinkAsync(Guid eventId, ShareLinkType type, string label, CancellationToken ct)
    {
        if (await db.ShareLinks.AnyAsync(l => l.EventId == eventId && l.Type == type && l.IsActive, ct)) return;
        await links.CreateAsync(eventId, new SaveShareLinkRequest(
            type, label, RequireRegistration: false, RegistrationFields.None,
            AllowSingleDownload: true, AllowBulkDownload: false, ExpiresAt: null, IsActive: true), ct);
    }
}

public sealed record DemoResetResult(bool Ran, string? SkipReason, int SeedPhotos, int Imported, int RemovedPhotos, int RemovedGuests)
{
    public static DemoResetResult Skipped(string reason) => new(false, reason, 0, 0, 0, 0);
}
