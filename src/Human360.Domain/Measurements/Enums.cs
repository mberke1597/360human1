namespace Human360.Domain.Measurements;

public enum MeasurementType
{
    Pulse,
    BloodPressure,
    BloodSugar,
    Temperature
}

/// <summary>Caregiver's overall impression. UI labels: İyi / Orta / Kötü.</summary>
public enum HealthStatus
{
    Good,
    Fair,
    Poor
}
