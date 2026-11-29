using Microsoft.AspNetCore.SignalR;

namespace FaultLens.Api.Hubs;

public sealed class IncidentsHub : Hub
{
    public Task JoinIncidentGroup(Guid incidentId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, $"incident:{incidentId}");

    public Task LeaveIncidentGroup(Guid incidentId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"incident:{incidentId}");
}