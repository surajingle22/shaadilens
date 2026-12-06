using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ShaadiLens.Api.Auth;
using ShaadiLens.Application.Events;
using ShaadiLens.Application.Photos;

namespace ShaadiLens.Api.Controllers;

public sealed record PublishRequest(bool IsPublished);

[ApiController]
[Route("api/v1/events")]
[Authorize(Policy = AuthConstants.AdminPolicy)]
public sealed class EventsController(EventService events, PhotoService photos) : ControllerBase
{
    /// <summary>All events — or, for the public demo login, only the demo event.</summary>
    [HttpGet]
    [DemoAllowed]
    public async Task<IReadOnlyList<EventSummaryDto>> List(CancellationToken ct)
    {
        var all = await events.ListAsync(ct);
        return User.DemoEventId() is { } demoEvent ? all.Where(e => e.Id == demoEvent).ToList() : all;
    }

    [HttpGet("{id:guid}")]
    [DemoAllowed(DemoScope.Event)]
    public Task<EventDto> Get(Guid id, CancellationToken ct) => events.GetAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<EventDto>> Create(SaveEventRequest req, CancellationToken ct)
    {
        var ev = await events.CreateAsync(req, ct);
        return CreatedAtAction(nameof(Get), new { id = ev.Id }, ev);
    }

    [HttpPut("{id:guid}")]
    public Task<EventDto> Update(Guid id, SaveEventRequest req, CancellationToken ct) => events.UpdateAsync(id, req, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await events.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/publish")]
    public async Task<IActionResult> Publish(Guid id, PublishRequest req, CancellationToken ct)
    {
        await events.SetPublishedAsync(id, req.IsPublished, ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/stats")]
    [DemoAllowed(DemoScope.Event)]
    public Task<EventStatsDto> Stats(Guid id, CancellationToken ct) => events.GetStatsAsync(id, ct);

    /// <summary>Do Guest-link guests see every highlight in the stories strip, or only the ones they are in?</summary>
    [HttpPut("{id:guid}/highlight-settings")]
    public async Task<IActionResult> HighlightSettings(Guid id, HighlightSettingsDto req, CancellationToken ct)
    {
        await events.UpdateHighlightSettingsAsync(id, req, ct);
        return NoContent();
    }

    /// <summary>Guest highlight reels on/off and photos per reel.</summary>
    [HttpPut("{id:guid}/reel-settings")]
    public async Task<IActionResult> ReelSettings(Guid id, Application.Reels.ReelSettingsDto req, CancellationToken ct)
    {
        await events.UpdateReelSettingsAsync(id, req, ct);
        return NoContent();
    }

    [HttpPut("{id:guid}/face-settings")]
    public async Task<IActionResult> FaceSettings(Guid id, FaceSettingsDto req, CancellationToken ct)
    {
        await events.UpdateFaceSettingsAsync(id, req, ct);
        return NoContent();
    }

    /// <summary>Threshold preview: how many matches at a given threshold (and a histogram for a slider).</summary>
    [HttpGet("{id:guid}/face-settings/preview")]
    [DemoAllowed(DemoScope.Event)]
    public Task<ThresholdPreviewDto> PreviewThreshold(Guid id, [FromQuery] float? threshold, CancellationToken ct) =>
        events.PreviewThresholdAsync(id, threshold, ct);

    /// <summary>Search again for every guest (background job) — use after changing thresholds.</summary>
    [HttpPost("{id:guid}/rematch")]
    public async Task<IActionResult> Rematch(Guid id, CancellationToken ct)
    {
        await events.RematchAllAsync(id, ct);
        return Accepted();
    }

    // ---------- collections ----------

    [HttpPost("{id:guid}/collections")]
    public Task<CollectionDto> AddCollection(Guid id, SaveCollectionRequest req, CancellationToken ct) =>
        events.AddCollectionAsync(id, req, ct);

    [HttpPut("{id:guid}/collections/{collectionId:guid}")]
    public async Task<IActionResult> UpdateCollection(Guid id, Guid collectionId, SaveCollectionRequest req, CancellationToken ct)
    {
        await events.UpdateCollectionAsync(id, collectionId, req, ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}/collections/{collectionId:guid}")]
    public async Task<IActionResult> DeleteCollection(Guid id, Guid collectionId, CancellationToken ct)
    {
        await events.DeleteCollectionAsync(id, collectionId, ct);
        return NoContent();
    }

    /// <summary>Body: collection ids in the new order.</summary>
    [HttpPut("{id:guid}/collections/order")]
    public async Task<IActionResult> ReorderCollections(Guid id, List<Guid> orderedIds, CancellationToken ct)
    {
        await events.ReorderCollectionsAsync(id, orderedIds, ct);
        return NoContent();
    }

    // ---------- photos ----------

    [HttpGet("{id:guid}/photos")]
    [DemoAllowed(DemoScope.Event)]
    public Task<Application.Common.PagedResult<PhotoDto>> Photos(Guid id, [FromQuery] PhotoQuery query, CancellationToken ct) =>
        photos.ListAsync(id, query, ct);

    [HttpPost("{id:guid}/photos/retry-failed")]
    public async Task<object> RetryFailed(Guid id, CancellationToken ct) => new { queued = await photos.RetryFailedAsync(id, ct) };

    /// <summary>Re-render web/thumb images with the current watermark setting (background jobs).</summary>
    [HttpPost("{id:guid}/photos/rebuild-images")]
    public async Task<object> RebuildImages(Guid id, CancellationToken ct) => new { queued = await photos.RebuildImagesAsync(id, ct) };

    // ---------- culling report ----------

    /// <summary>Counts for the Blurry / Eyes closed / Duplicates filter chips.</summary>
    [HttpGet("{id:guid}/photos/culling")]
    [DemoAllowed(DemoScope.Event)]
    public Task<CullingSummaryDto> Culling(Guid id, [FromQuery] Guid? collectionId, CancellationToken ct) =>
        photos.GetCullingSummaryAsync(id, collectionId, ct);

    /// <summary>Run the culling analysis on photos processed before it existed (faces and matches are untouched).</summary>
    [HttpPost("{id:guid}/photos/analyze-quality")]
    public async Task<object> AnalyzeQuality(Guid id, CancellationToken ct) => new { queued = await photos.AnalyzeExistingAsync(id, ct) };

    /// <summary>Good candidates for the guests' highlights strip (not marked yet).</summary>
    [HttpGet("{id:guid}/photos/highlight-suggestions")]
    [DemoAllowed(DemoScope.Event)]
    public Task<IReadOnlyList<PhotoDto>> HighlightSuggestions(Guid id, [FromQuery] int count = 24, CancellationToken ct = default) =>
        photos.SuggestHighlightsAsync(id, count, ct);

    /// <summary>Mark / unmark several photos as highlights.</summary>
    [HttpPost("{id:guid}/photos/highlights")]
    public async Task<object> SetHighlights(Guid id, SetHighlightsRequest req, CancellationToken ct) =>
        new { changed = await photos.SetHighlightsAsync(id, req.PhotoIds, req.IsHighlight, ct) };

    /// <summary>Hide every near-duplicate except the keeper of its burst.</summary>
    [HttpPost("{id:guid}/photos/hide-burst-extras")]
    public async Task<object> HideBurstExtras(Guid id, [FromQuery] Guid? collectionId, CancellationToken ct) =>
        new { hidden = await photos.HideBurstExtrasAsync(id, collectionId, ct) };
}
