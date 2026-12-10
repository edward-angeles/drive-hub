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
    public async Task<IActionResult> Index()
    {
        var buyerId = GetUserId();
        if (string.IsNullOrWhiteSpace(buyerId))
            return Challenge();

        var items = await cartRepository.GetByBuyerUidAsync(buyerId);
        foreach (var item in items)
        {
            var part = await partRepository.GetAsync(item.PartId);
            item.AvailableQuantity = Math.Max(0, part?.Quantity ?? 0);
        }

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
            if (part.Quantity <= 0)
        {
            TempData["Error"] = "This part is out of stock.";
            return RedirectToAction("Details", "Parts", new { id = partId });
        }

        if (quantity < 1)
            quantity = 1;

        await cartRepository.AddAsync(buyerId, part, quantity);
        TempData["Success"] = $"{part.Name} was added to your cart.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(string partId, int quantity)
    {
        var buyerId = GetUserId();
        if(string.IsNullOrWhiteSpace(buyerId))
            return Challenge();
        if (string.IsNullOrWhiteSpace(partId))
            return NotFound();

        var part = await partRepository.GetAsync(partId);
        if (part == null)
            return NotFound();

        if (quantity < 1)
            quantity = 1;

        if (quantity > part.Quantity)
            quantity = part.Quantity;

        if (part.Quantity < 1)
        {
            TempData["Error"] = "This part is out of stock.";
            return RedirectToAction(nameof(Index));
        }

        var updated = await cartRepository.UpdateQuantityForBuyerAsync(
            buyerId,
            partId,
            quantity);

        if (!updated)
            return NotFound();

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
