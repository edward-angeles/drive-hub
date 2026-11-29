using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveHub.Controllers;

[Authorize]
public class CompareController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
