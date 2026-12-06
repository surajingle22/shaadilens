using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using ShaadiLens.Application.Abstractions;

namespace ShaadiLens.Api.Auth;

/// <summary>What the id in the route refers to, so the guard can check it belongs to the demo event.</summary>
public enum DemoScope
{
    /// <summary>No event involved (e.g. "who am I").</summary>
    None,
    /// <summary>The route value is an event id.</summary>
    Event,
    /// <summary>The route value is a photo id.</summary>
    Photo,
    /// <summary>The route value is a share-link id.</summary>
    ShareLink,
}

/// <summary>
/// Marks an action the public demo admin may call. Everything NOT marked is refused with 403 for the demo
/// (allowlist, so a new endpoint is safe by default). Only put this on read-only actions.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DemoAllowedAttribute(DemoScope scope = DemoScope.None, string routeKey = "id") : Attribute
{
    public DemoScope Scope { get; } = scope;
    public string RouteKey { get; } = routeKey;
}

public static class DemoClaims
{
    public static bool IsDemo(this ClaimsPrincipal user) => user.IsInRole(AuthConstants.DemoRole);

    /// <summary>The event the demo admin may see; null for everyone else.</summary>
    public static Guid? DemoEventId(this ClaimsPrincipal user) =>
        user.IsDemo() && Guid.TryParse(user.FindFirstValue(AuthConstants.DemoEventClaim), out var id) ? id : null;
}

/// <summary>
/// Global MVC filter (runs on every controller action): for the demo admin, only [DemoAllowed] actions on the demo
/// event get through. Everything else — other events, deleting, settings, purging, guests' selfies — is a 403 from
/// the API itself, whatever the Angular app shows. Real admins and guests are not affected.
/// </summary>
public sealed class DemoGuardFilter(IAppDbContext db) : IAsyncAuthorizationFilter
{
    public const string ReadOnlyMessage = "This is a read-only demo: changes are switched off.";

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (!user.IsDemo()) return;
        // Public endpoints (guest links, media, login) work for everyone, demo visitors included: the guard only
        // covers actions that require a login.
        var metadata = context.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().Any() ||
            !metadata.OfType<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any())
            return;

        var allowed = (context.ActionDescriptor as ControllerActionDescriptor)?.MethodInfo
            .GetCustomAttributes(typeof(DemoAllowedAttribute), false).OfType<DemoAllowedAttribute>().FirstOrDefault();
        if (allowed is null)
        {
            context.Result = Forbidden(ReadOnlyMessage);
            return;
        }
        if (allowed.Scope == DemoScope.None) return;

        var demoEvent = user.DemoEventId();
        if (demoEvent is null || !Guid.TryParse(context.RouteData.Values[allowed.RouteKey]?.ToString(), out var id))
        {
            context.Result = Forbidden("Not part of the demo.");
            return;
        }

        var ct = context.HttpContext.RequestAborted;
        Guid? eventId = allowed.Scope switch
        {
            DemoScope.Event => id,
            DemoScope.Photo => await db.Photos.Where(p => p.Id == id).Select(p => (Guid?)p.EventId).FirstOrDefaultAsync(ct),
            DemoScope.ShareLink => await db.ShareLinks.Where(l => l.Id == id).Select(l => (Guid?)l.EventId).FirstOrDefaultAsync(ct),
            _ => null,
        };
        // Same answer for "doesn't exist" and "someone else's": nothing about other events leaks.
        if (eventId != demoEvent) context.Result = Forbidden("Not part of the demo.");
    }

    private static ObjectResult Forbidden(string detail) => new(new ProblemDetails
    {
        Status = StatusCodes.Status403Forbidden,
        Title = "Forbidden",
        Detail = detail,
    })
    { StatusCode = StatusCodes.Status403Forbidden };
}
