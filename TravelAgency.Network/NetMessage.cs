using System.Text.Json;
using System.Text.Json.Serialization;

namespace TravelAgency.Network;

/// <summary>One application message. It travels as a length-prefixed UTF-8 JSON frame (see MessageFramer).</summary>
public sealed class NetMessage
{
    public string Type { get; set; } = "";
    /// <summary>Correlates a Reply with the request that caused it (0 for server pushes).</summary>
    public int RequestId { get; set; }
    public string Sender { get; set; } = "";
    public bool Ok { get; set; } = true;
    public string Text { get; set; } = "";
    /// <summary>Optional JSON payload (a trip list, a booking request, ...).</summary>
    public string Data { get; set; } = "";

    public static NetMessage Create(string type, string text = "", object? data = null) => new()
    {
        Type = type,
        Text = text,
        Data = data is null ? "" : JsonSerializer.Serialize(data)
    };

    public T? ReadData<T>() => string.IsNullOrEmpty(Data) ? default : JsonSerializer.Deserialize<T>(Data);
}

/// <summary>Message types understood by the Reception server and client.</summary>
public static class MessageTypes
{
    // Client -> server requests
    public const string Login = "Login";
    public const string ListTrips = "ListTrips";
    public const string ListClients = "ListClients";
    public const string Availability = "Availability";
    public const string BookRequest = "BookRequest";
    public const string Echo = "Echo";
    public const string Chat = "Chat";

    // Server -> client
    public const string Reply = "Reply";
    public const string Notification = "Notification";
    public const string Broadcast = "Broadcast";
    public const string ServerShutdown = "ServerShutdown";
}

public sealed record LoginRequestDto(string Username, string Password);

public sealed record TripInfo(int Id, string Destination, DateTime Departure, int Duration, decimal Price, int AvailableSeats);

public sealed record ClientSummary(int Id, string Name, string Email)
{
    [JsonIgnore]
    public string Label => $"{Name} · {Email}";
}

public sealed record BookingRequestDto(int ClientId, int TripId, int Travelers, string Requests);
