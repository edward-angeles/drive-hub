using DriveHub.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveHub.Controllers;

[Authorize]
public class CompareController(PartRepository parts) : Controller
{
    public async Task<IActionResult> Index([FromQuery] string[]? ids)
    {
        var selectedIds = (ids ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id) && !id.Contains('/') && !id.Contains('\\'))
            .Distinct(StringComparer.Ordinal)
            .Take(3);
        var selected = await Task.WhenAll(selectedIds.Select(parts.GetAsync));
        return View(selected.Where(part => part != null).Select(part => part!).ToList());
    }
}
