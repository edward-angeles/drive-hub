using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveHub.Controllers;

[Authorize]
public class CartController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
