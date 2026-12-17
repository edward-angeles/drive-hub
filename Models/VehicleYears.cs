namespace DriveHub.Models;

public static class VehicleYears
{
    public const int Minimum = 1996;

    public static int Maximum => DateTime.UtcNow.Year + 2;

    public static bool Includes(int year) =>
        year >= Minimum && year <= Maximum;
}
