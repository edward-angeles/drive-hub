using Microsoft.AspNetCore.Authorization;
using DriveHub.Services;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace DriveHub.Controllers;

[Authorize]
public class CartController(CartRepository cartRepository, PartRepository partRepository) : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
