using Microsoft.AspNetCore.Authorization;
using DriveHub.Services;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace DriveHub.Controllers;

[Authorize]
public class CartController(CartRepository cartRepository, PartRepository partRepository) : Controller
{
    private string? GetUserId()
    {
        return User.FindFirstValue(
            ClaimTypes.NameIdentifier);
    }
    public IActionResult Index()
    {
        var buyerId = GetUserId();
        if(string.IsNullOrWhiteSpace(buyerId))
            return Challenge();
            var items = cartRepository.GetByBuyerUidAsync(buyerId);
        return View(items);
    }
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(string partId, int quantity)
    {
        var buyerId = GetUserId();
        if(string.IsNullOrWhiteSpace(buyerId))
            return Challenge();
        if(string.IsNullOrWhiteSpace(partId))
        return NotFound();
        var part = await partRepository.GetAsync(partId);
        if(part == null)
            return NotFound();
            if(part.Quantity <= 0)
        {
            TempData["ErrorMessage"] = "The part is out of stock.";
            return RedirectToAction(nameof(Index));
        }
        if(quantity < 1)
        quantity = 1;
        await cartRepository.AddAsync(buyerId, part, quantity);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(string partId, int quantity)
    {
        var buyerId = GetUserId();
        if(string.IsNullOrWhiteSpace(buyerId))
            return Challenge();
        if(string.IsNullOrWhiteSpace(partId))
            return NotFound();
        var part = await cartRepository.GetAsync(partId);
        if(part == null)
            return NotFound();
        if(quantity < 1)
            quantity = 1;
        await cartRepository.UpdateQuantityForBuyerAsync(buyerId, partId, quantity);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(string partId)
    {
        var buyerId = GetUserId();
        if(string.IsNullOrWhiteSpace(buyerId))
            return Challenge();
        if(!string.IsNullOrWhiteSpace(partId))
        await cartRepository.DeleteForBuyerAsync(buyerId, partId);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Clear()
    {
        var buyerId = GetUserId();
        if(string.IsNullOrWhiteSpace(buyerId))
            return Challenge();
        await cartRepository.ClearAsync(buyerId);
        return RedirectToAction(nameof(Index));
    }


     
}
