using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShaadiLens.Domain.Enums;
using ShaadiLens.Infrastructure.Demo;
using ShaadiLens.Infrastructure.Persistence;
using ShaadiLens.Tests.Support;
using static ShaadiLens.Tests.Support.FakeFaceEngine;
using static ShaadiLens.Tests.Support.TestApi;

namespace ShaadiLens.Tests.Api;

/// <summary>Nightly demo reset: back to the seed photos, visitors' guests removed, and never touches anything else.</summary>
[Collection(DbCollection.Name)]
public sealed class DemoResetTests(PostgresFixture pg) : IDisposable
{
    private readonly ApiFactory _factory = new(pg);
    private readonly string _seed = Path.Combine(Path.GetTempPath(), "shaadilens-demo-seed", Guid.NewGuid().ToString("N"));
    private readonly List<WebApplicationFactory<Program>> _apps = [];

    public void Dispose()
    {
        foreach (var a in _apps) a.Dispose();
        _factory.Dispose();
        try { Directory.Delete(_seed, recursive: true); } catch (IOException) { }
    }

    private void SeedPhoto(string relativePath, string seed)
    {
        var path = Path.Combine(_seed, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, TestImages.CameraJpeg(800, 600, orientation: 1, seed: seed));
    }

    private async Task<DemoResetResult> RunAsync(Guid demoEvent, bool reset, int maxPhotos = 200)
    {
        var app = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Demo:Username", "demo");
            b.UseSetting("Demo:Password", "demo-password");
            b.UseSetting("Demo:EventId", demoEvent.ToString());
            b.UseSetting("Demo:SeedFolder", _seed);
            b.UseSetting("Demo:MaxPhotos", maxPhotos.ToString());
        });
        _apps.Add(app);
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<DemoResetJob>().RunAsync(reset, CancellationToken.None);
    }

    private async Task<(int Photos, int Guests, int Links)> CountsAsync(Guid eventId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Photos.CountAsync(p => p.EventId == eventId),
                await db.Guests.CountAsync(g => g.EventId == eventId),
                await db.ShareLinks.CountAsync(l => l.EventId == eventId));
    }

    [Fact]
    public async Task Seed_imports_the_photos_once_into_matching_collections_and_creates_guest_and_full_links()
    {
        var admin = await _factory.CreateAdminClientAsync();
        var demo = await CreateEventAsync(admin);
        SeedPhoto("a.jpg", "a");
        SeedPhoto($"{demo.Collections[1].Name}/b.jpg", "b");

        var first = await RunAsync(demo.Id, reset: false);
        first.Ran.Should().BeTrue();
        first.Imported.Should().Be(2);

        var again = await RunAsync(demo.Id, reset: false);
        again.Imported.Should().Be(0, "identical files are recognised, so re-running changes nothing");

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var photos = await db.Photos.Where(p => p.EventId == demo.Id).ToListAsync();
        photos.Should().HaveCount(2);
        photos.Single(p => p.OriginalFileName == "b.jpg").CollectionId.Should().Be(demo.Collections[1].Id);
        photos.Single(p => p.OriginalFileName == "a.jpg").CollectionId.Should().Be(demo.Collections[0].Id);
        var links = await db.ShareLinks.Where(l => l.EventId == demo.Id).ToListAsync();
        links.Select(l => l.Type).Should().BeEquivalentTo([ShareLinkType.Guest, ShareLinkType.Full]);
        links.Should().OnlyContain(l => !l.RequireRegistration, "the demo never asks visitors for contact details");
    }

    [Fact]
    public async Task Reset_removes_extra_photos_and_visitors_but_never_touches_another_event()
    {
        var admin = await _factory.CreateAdminClientAsync();
        var demo = await CreateEventAsync(admin);
        var priv = await CreateEventAsync(admin);
        SeedPhoto("a.jpg", "a");
        await RunAsync(demo.Id, reset: false);

        // Things that pile up: an extra photo and a visitor in the demo; real data in the private event.
        await AddProcessedPhotoAsync(_factory, admin, demo.Id, demo.Collections[0].Id, Face(1));
        var demoLink = await CreateLinkAsync(admin, demo.Id, ShareLinkType.Guest);
        await GuestClientAsync(_factory, demoLink.Token, UnitVector(1), "Visitor");
        await AddProcessedPhotoAsync(_factory, admin, priv.Id, priv.Collections[0].Id, Face(2));
        var privLink = await CreateLinkAsync(admin, priv.Id, ShareLinkType.Guest);
        await GuestClientAsync(_factory, privLink.Token, UnitVector(2), "Aunt");
        var privateBefore = await CountsAsync(priv.Id);

        var result = await RunAsync(demo.Id, reset: true);

        result.RemovedPhotos.Should().Be(1);
        result.RemovedGuests.Should().Be(1);
        var after = await CountsAsync(demo.Id);
        after.Photos.Should().Be(1);
        after.Guests.Should().Be(0);
        (await CountsAsync(priv.Id)).Should().Be(privateBefore, "only the demo event is ever touched");
    }

    [Fact]
    public async Task Reset_refuses_an_event_with_too_many_photos_for_a_demo()
    {
        var admin = await _factory.CreateAdminClientAsync();
        var real = await CreateEventAsync(admin);
        await AddProcessedPhotoAsync(_factory, admin, real.Id, real.Collections[0].Id, Face(1));
        await AddProcessedPhotoAsync(_factory, admin, real.Id, real.Collections[0].Id, Face(2));
        var link = await CreateLinkAsync(admin, real.Id, ShareLinkType.Guest);
        await GuestClientAsync(_factory, link.Token, UnitVector(1), "Aunt");
        SeedPhoto("a.jpg", "a");
        var before = await CountsAsync(real.Id);

        // Like a wrong DEMO_EVENT_ID pointing at a real wedding.
        var result = await RunAsync(real.Id, reset: true, maxPhotos: 1);

        result.Ran.Should().BeFalse();
        result.SkipReason.Should().Contain("too many photos");
        (await CountsAsync(real.Id)).Should().Be(before);
    }

    [Fact]
    public async Task Reset_does_nothing_without_seed_photos()
    {
        var admin = await _factory.CreateAdminClientAsync();
        var demo = await CreateEventAsync(admin);
        await AddProcessedPhotoAsync(_factory, admin, demo.Id, demo.Collections[0].Id, Face(1));
        var before = await CountsAsync(demo.Id);

        var result = await RunAsync(demo.Id, reset: true); // seed folder doesn't exist / is empty

        result.Ran.Should().BeFalse();
        (await CountsAsync(demo.Id)).Should().Be(before, "a missing seed mount must never empty the demo");
    }
}
