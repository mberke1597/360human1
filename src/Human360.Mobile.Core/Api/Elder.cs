namespace Human360.Mobile.Core.Api;

/// <summary>GET /api/elders/{id}</summary>
public sealed record Elder(int Id, string FullName, DateOnly BirthDate, int Age);
