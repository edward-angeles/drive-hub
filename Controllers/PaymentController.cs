using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveHub.Controllers;

[Authorize]
public class PaymentController : Controller
{
    [HttpGet]
    public IActionResult Checkout()
    {
        return View();
    }
}