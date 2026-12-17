using DriveHub.Models;
using DriveHub.Services;
using Microsoft.AspNetCore.Mvc;

namespace DriveHub.Controllers;

[Route("api/vehicles")]
public class VehiclesController(
    VehicleApiService vehicleService) : Controller
{
    // GET /api/vehicles/makes
    [HttpGet("makes")]
    public Task<IActionResult> GetMakes()
    {
        return ReadVehicles(async () =>
            Ok(await vehicleService.GetMakesAsync()));
    }

    // GET /api/vehicles/models?makeId=448&year=2020
    [HttpGet("models")]
    public Task<IActionResult> GetModels(int makeId, int year)
    {
        if (makeId <= 0 || !VehicleYears.Includes(year))
        {
            return Task.FromResult<IActionResult>(BadRequest(
                new { error = "Invalid make or year." }));
        }

        return ReadVehicles(async () =>
            Ok(await vehicleService.GetModelsAsync(makeId, year)));
    }

    private async Task<IActionResult> ReadVehicles(Func<Task<IActionResult>> read)
    {
        try
        {
            return await read();
        }
        catch (HttpRequestException)
        {
            return StatusCode(503,
                new { error = "Vehicle API unavailable." });
        }
        catch (TaskCanceledException)
        {
            return StatusCode(504,
                new { error = "Vehicle API timed out." });
        }
    }
}
