namespace ShaadiLens.Application.Demo;

/// <summary>
/// Public read-only demo (for a portfolio / résumé link). Configured only through environment variables:
///   Demo__Username   (DEMO_ADMIN_USERNAME)   login name of the demo admin
///   Demo__Password   (DEMO_ADMIN_PASSWORD)   its password
///   Demo__EventId    (DEMO_EVENT_ID)         the ONLY event the demo admin can see
/// All three must be set, otherwise the demo login does not exist. The demo admin never gets the real Admin
/// role: it can read the demo event and nothing else, and every change is refused with 403.
/// </summary>
public sealed class DemoOptions
{
    public const string Section = "Demo";

    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public Guid? EventId { get; set; }

    /// <summary>Royalty-free sample photos that make up the demo event (sub-folder name = collection name).</summary>
    public string SeedFolder { get; set; } = "/data/demo-seed";

    /// <summary>When the demo event is reset to the seed (cron, UTC). Default 21:30 UTC = 03:00 IST, nightly.</summary>
    public string ResetCron { get; set; } = "30 21 * * *";

    /// <summary>
    /// Safety net: the reset refuses to touch an event with more photos than this. A demo has a few dozen sample
    /// photos; a real wedding has hundreds — so a wrong DEMO_EVENT_ID can never wipe a real gallery.
    /// </summary>
    public int MaxPhotos { get; set; } = 200;

    public bool Enabled =>
        !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password) && EventId is { } id && id != Guid.Empty;
}
