using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Tammoa.Helper;
using Tammoa.Models;
using Tammoa.Services;

namespace Tammoa.Api;

public static class ChatEndpoints
{
    public static void MapChatEndpoints(this WebApplication app, IChatService chat, ISchedulerService scheduler)
    {
        app.MapGet("/api/flows/{id}/chat", (string id) => EndpointHelpers.TrySync(() => JsonHelper.Ok(chat.Get(id))));

        app.MapPost("/api/flows/{id}/chat/messages", (string id, HttpRequest req) => EndpointHelpers.Try(async () =>
        {
            var body = await JsonHelper.ReadBodyAsync<SendChatRequest>(req);
            return JsonHelper.Ok(chat.Send(id, body?.Text), StatusCodes.Status202Accepted);
        }));

        app.MapPost("/api/flows/{id}/chat/cancel", (string id) => EndpointHelpers.TrySync(() =>
        {
            chat.Cancel(id);
            return Results.NoContent();
        }));

        app.MapDelete("/api/flows/{id}/chat", (string id) => EndpointHelpers.TrySync(() =>
        {
            chat.Clear(id);
            return Results.NoContent();
        }));

        app.MapGet("/api/schedules", () => EndpointHelpers.TrySync(() => JsonHelper.Ok(scheduler.List())));
    }
}
