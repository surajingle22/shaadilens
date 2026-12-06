using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using ShaadiLens.Api.Auth;
using ShaadiLens.Api.Controllers;
using ShaadiLens.Application.Events;
using ShaadiLens.Application.Guests;
using ShaadiLens.Application.Uploads;
using ShaadiLens.Domain.Enums;
using ShaadiLens.Tests.Support;
using static ShaadiLens.Tests.Support.FakeFaceEngine;
using static ShaadiLens.Tests.Support.TestApi;

namespace ShaadiLens.Tests.Api;

/// <summary>
/// The public demo login (DEMO_ADMIN_*): sees ONLY the demo event, changes nothing (403 from the API), and never
/// reaches a private event, settings, uploads, guests' contact details or selfies. The real admin is unaffected.
/// </summary>
[Collection(DbCollection.Name)]
public sealed class DemoAccessTests(PostgresFixture pg) : IDisposable
{
    private const string DemoUser = "demo@shaadilens.test";
    private const string DemoPassword = "demo-password-for-tests";

    private readonly ApiFactory _factory = new(pg);
    private WebApplicationFactory<Program>? _demoApp;

    public void Dispose()
    {
        _demoApp?.Dispose();
        _factory.Dispose();
    }

    private sealed record World(Guid DemoEvent, Guid DemoPhoto, Guid DemoGuest, string DemoLinkToken,
        Guid PrivateEvent, Guid PrivatePhoto, Guid PrivateLink, Guid PrivateGuest);

    /// <summary>A demo event and a "private engagement" event, each with a photo, a share link and a guest.</summary>
    private async Task<World> BuildWorldAsync(HttpClient admin)
    {
        var demo = await CreateEventAsync(admin);
        var priv = await CreateEventAsync(admin);
        var demoPhoto = await AddProcessedPhotoAsync(_factory, admin, demo.Id, demo.Collections[0].Id, Face(1));
        var privPhoto = await AddProcessedPhotoAsync(_factory, admin, priv.Id, priv.Collections[0].Id, Face(2));

        const RegistrationFields all = RegistrationFields.Name | RegistrationFields.Phone | RegistrationFields.Email;
        var demoLink = await CreateLinkAsync(admin, demo.Id, ShareLinkType.Guest, fields: all);
        var privLink = await CreateLinkAsync(admin, priv.Id, ShareLinkType.Guest, fields: all);
        await RegisterWithContactAsync(demoLink.Token, "Recruiter");
        await RegisterWithContactAsync(privLink.Token, "Aunt");

        var demoGuests = await admin.GetFromJsonAsync<List<GuestAdminDto>>($"/api/v1/events/{demo.Id}/guests", Json.Options);
        var privGuests = await admin.GetFromJsonAsync<List<GuestAdminDto>>($"/api/v1/events/{priv.Id}/guests", Json.Options);
        return new World(demo.Id, demoPhoto, demoGuests![0].Id, demoLink.Token, priv.Id, privPhoto, privLink.Id, privGuests![0].Id);
    }

    private async Task RegisterWithContactAsync(string token, string name)
    {
        _factory.Faces.NextSelfie = GoodSelfie(UnitVector(7));
        var form = new MultipartFormDataContent
        {
            { new StringContent(name), "name" },
            { new StringContent("+919800000000"), "phone" },
            { new StringContent($"{name.ToLowerInvariant()}@example.com"), "email" },
            { new StringContent("true"), "consent" },
        };
        var selfie = new ByteArrayContent(TestImages.CameraJpeg(600, 800, orientation: 1, seed: name));
        selfie.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(selfie, "selfie", "selfie.jpg");
        (await _factory.CreateClient().PostAsync($"/api/v1/public/links/{token}/register", form)).EnsureSuccessStatusCode();
    }

    /// <summary>The same API (same database) started with the DEMO_* settings.</summary>
    private WebApplicationFactory<Program> DemoApp(Guid demoEvent) =>
        _demoApp ??= _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Demo:Username", DemoUser);
            b.UseSetting("Demo:Password", DemoPassword);
            b.UseSetting("Demo:EventId", demoEvent.ToString());
        });

    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> app, string user, string password)
    {
        var client = app.CreateClient();
        (await client.PostAsJsonAsync("/api/v1/auth/login", new { email = user, password })).EnsureSuccessStatusCode();
        return client;
    }

    [Fact]
    public async Task Demo_login_sees_only_the_demo_event_and_cannot_reach_the_private_one()
    {
        var w = await BuildWorldAsync(await _factory.CreateAdminClientAsync());
        var app = DemoApp(w.DemoEvent);
        var demo = await LoginAsync(app, DemoUser, DemoPassword);

        var me = await demo.GetFromJsonAsync<AdminSessionResponse>("/api/v1/auth/me", Json.Options);
        me!.IsDemo.Should().BeTrue();
        me.DemoEventId.Should().Be(w.DemoEvent);

        var events = await demo.GetFromJsonAsync<List<EventSummaryDto>>("/api/v1/events", Json.Options);
        events!.Select(e => e.Id).Should().Equal(w.DemoEvent);

        // Allowed reads on the demo event
        foreach (var url in new[]
        {
            $"/api/v1/events/{w.DemoEvent}", $"/api/v1/events/{w.DemoEvent}/stats", $"/api/v1/events/{w.DemoEvent}/photos",
            $"/api/v1/events/{w.DemoEvent}/photos/culling", $"/api/v1/events/{w.DemoEvent}/people",
            $"/api/v1/events/{w.DemoEvent}/share-links", $"/api/v1/events/{w.DemoEvent}/guests", $"/api/v1/photos/{w.DemoPhoto}",
        })
            (await demo.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.OK, url);

        // The same reads on the private event: 403, never its data
        foreach (var url in new[]
        {
            $"/api/v1/events/{w.PrivateEvent}", $"/api/v1/events/{w.PrivateEvent}/stats", $"/api/v1/events/{w.PrivateEvent}/photos",
            $"/api/v1/events/{w.PrivateEvent}/photos/culling", $"/api/v1/events/{w.PrivateEvent}/people",
            $"/api/v1/events/{w.PrivateEvent}/share-links", $"/api/v1/events/{w.PrivateEvent}/guests",
            $"/api/v1/events/{w.PrivateEvent}/selections", $"/api/v1/photos/{w.PrivatePhoto}",
            $"/api/v1/share-links/{w.PrivateLink}/qr.png", $"/api/v1/guests/{w.PrivateGuest}/matches",
            $"/api/v1/events/{Guid.NewGuid()}",
        })
            (await demo.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Forbidden, url);
    }

    [Fact]
    public async Task Demo_login_cannot_change_anything()
    {
        var w = await BuildWorldAsync(await _factory.CreateAdminClientAsync());
        var demo = await LoginAsync(DemoApp(w.DemoEvent), DemoUser, DemoPassword);
        var save = new SaveEventRequest("Hacked", null, null, null, null, false, null, true, null);

        var attempts = new (string What, Func<Task<HttpResponseMessage>> Send)[]
        {
            ("delete demo event", () => demo.DeleteAsync($"/api/v1/events/{w.DemoEvent}")),
            ("delete private event", () => demo.DeleteAsync($"/api/v1/events/{w.PrivateEvent}")),
            ("delete photo", () => demo.DeleteAsync($"/api/v1/photos/{w.DemoPhoto}")),
            ("hide photo", () => demo.PatchAsJsonAsync($"/api/v1/photos/{w.DemoPhoto}", new UpdatePhotoRequestBody(true))),
            ("edit event", () => demo.PutAsJsonAsync($"/api/v1/events/{w.DemoEvent}", save)),
            ("create event", () => demo.PostAsJsonAsync("/api/v1/events", save)),
            ("unpublish", () => demo.PostAsJsonAsync($"/api/v1/events/{w.DemoEvent}/publish", new { isPublished = false })),
            ("face settings", () => demo.PutAsJsonAsync($"/api/v1/events/{w.DemoEvent}/face-settings", new { })),
            ("rematch", () => demo.PostAsync($"/api/v1/events/{w.DemoEvent}/rematch", null)),
            ("create link", () => demo.PostAsJsonAsync($"/api/v1/events/{w.DemoEvent}/share-links", new { type = "Full" })),
            ("delete guest", () => demo.DeleteAsync($"/api/v1/guests/{w.DemoGuest}")),
            ("guest selfie image", () => demo.GetAsync($"/api/v1/guests/{w.DemoGuest}/matches")),
            ("settings", () => demo.GetAsync("/api/v1/settings")),
            ("vapid keys", () => demo.PostAsync("/api/v1/settings/vapid-keys", null)),
            ("diagnostics", () => demo.GetAsync("/api/v1/diagnostics/face-engine")),
            ("upload", () => demo.PostAsJsonAsync($"/api/v1/events/{w.DemoEvent}/uploads",
                new InitUploadRequest(Guid.NewGuid(), "x.jpg", 10))),
        };
        foreach (var (what, send) in attempts)
            (await send()).StatusCode.Should().Be(HttpStatusCode.Forbidden, what);

        // Nothing changed
        var admin = await _factory.CreateAdminClientAsync();
        (await admin.GetAsync($"/api/v1/photos/{w.DemoPhoto}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<EventDto>($"/api/v1/events/{w.DemoEvent}", Json.Options))!.Name.Should().NotBe("Hacked");
        (await admin.GetFromJsonAsync<List<GuestAdminDto>>($"/api/v1/events/{w.DemoEvent}/guests", Json.Options)).Should().HaveCount(1);
    }

    private sealed record UpdatePhotoRequestBody(bool IsHidden);

    [Fact]
    public async Task Demo_sees_guests_without_phone_or_email_while_the_admin_still_does()
    {
        var w = await BuildWorldAsync(await _factory.CreateAdminClientAsync());
        var demo = await LoginAsync(DemoApp(w.DemoEvent), DemoUser, DemoPassword);

        var seenByDemo = (await demo.GetFromJsonAsync<List<GuestAdminDto>>($"/api/v1/events/{w.DemoEvent}/guests", Json.Options))!.Single();
        seenByDemo.Name.Should().Be("Recruiter");
        seenByDemo.Phone.Should().BeNull();
        seenByDemo.Email.Should().BeNull();

        var admin = await LoginAsync(DemoApp(w.DemoEvent), ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        var seenByAdmin = (await admin.GetFromJsonAsync<List<GuestAdminDto>>($"/api/v1/events/{w.DemoEvent}/guests", Json.Options))!.Single();
        seenByAdmin.Email.Should().Be("recruiter@example.com");
    }

    [Fact]
    public async Task Real_admin_is_unaffected_and_public_guest_links_still_work_for_a_demo_visitor()
    {
        var w = await BuildWorldAsync(await _factory.CreateAdminClientAsync());
        var app = DemoApp(w.DemoEvent);

        var admin = await LoginAsync(app, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        (await admin.GetFromJsonAsync<AdminSessionResponse>("/api/v1/auth/me", Json.Options))!.IsDemo.Should().BeFalse();
        var all = await admin.GetFromJsonAsync<List<EventSummaryDto>>("/api/v1/events", Json.Options);
        all!.Select(e => e.Id).Should().Contain([w.DemoEvent, w.PrivateEvent]);
        (await admin.GetAsync($"/api/v1/events/{w.PrivateEvent}/photos")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Logged in as demo in this browser, the visitor opens the demo guest link: public endpoints are not blocked.
        var demo = await LoginAsync(app, DemoUser, DemoPassword);
        (await demo.GetAsync($"/api/v1/public/links/{w.DemoLinkToken}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Demo_login_needs_the_right_password_and_all_three_settings()
    {
        var w = await BuildWorldAsync(await _factory.CreateAdminClientAsync());

        var wrong = await DemoApp(w.DemoEvent).CreateClient().PostAsJsonAsync("/api/v1/auth/login", new { email = DemoUser, password = "nope" });
        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The base app has no DEMO_* settings: the demo login doesn't exist there.
        var off = await _factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new { email = DemoUser, password = DemoPassword });
        off.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>docker-compose passes DEMO_* as empty strings when they're not set: that must mean "demo off", not crash.</summary>
    [Fact]
    public void Empty_demo_settings_mean_demo_off()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Demo:Username"] = "", ["Demo:Password"] = "", ["Demo:EventId"] = "" })
            .Build();
        var opts = ConfigurationBinder.Get<ShaadiLens.Application.Demo.DemoOptions>(config.GetSection("Demo"))!;
        opts.EventId.Should().BeNull();
        opts.Enabled.Should().BeFalse();
    }

    /// <summary>Guard rail for future changes: [DemoAllowed] may only ever be put on read-only (GET) actions.</summary>
    [Fact]
    public void Every_demo_allowed_action_is_a_read()
    {
        var actions = typeof(AuthController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<DemoAllowedAttribute>() is not null)
            .ToList();

        actions.Should().NotBeEmpty();
        foreach (var m in actions)
            m.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().SelectMany(a => a.HttpMethods)
                .Should().OnlyContain(verb => verb == "GET", $"{m.DeclaringType!.Name}.{m.Name} is [DemoAllowed]");
    }
}
