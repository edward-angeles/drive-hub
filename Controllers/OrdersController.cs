
using DriveHub.Models;
using DriveHub.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace DriveHub.Controllers;

[Authorize]
public class OrdersController(
    OrderRepository repo) : Controller
{
    // BUYER ORDER HISTORY
    // GET: /Orders
    // GET: /Orders/Index
    public async Task<IActionResult> Index()
    {
        var buyerId = User.GetUserId();

        if (string.IsNullOrWhiteSpace(buyerId))
            return Challenge();

        var orders = await repo.GetByBuyerAsync(buyerId);
        var itemGroups = await Task.WhenAll(orders.Select(async order =>
            (order.Id, Items: await repo.GetItemsAsync(order.Id))));

        ViewBag.ItemsByOrder = itemGroups.ToDictionary(
            group => group.Id,
            group => group.Items);

        return View(orders);
    }

    // BUYER ORDER DETAILS
    // GET: /Orders/Details/{id}
    public async Task<IActionResult> Details(string id)
    {
        var buyerId = User.GetUserId();

        if (string.IsNullOrWhiteSpace(buyerId))
            return Challenge();

        if (string.IsNullOrWhiteSpace(id))
            return NotFound();

        var order = await repo.GetForBuyerAsync(
            id, buyerId);

        if (order == null)
            return NotFound();

        var items = await repo.GetItemsForBuyerAsync(
            id, buyerId);

        ViewBag.OrderItems = items;

        return View(order);
    }

    // SELLER ORDER DASHBOARD
    // GET: /Orders/Seller
    [Authorize(Roles = "Seller")]
    public async Task<IActionResult> Seller()
    {
        var sellerId = User.GetUserId();

        if (string.IsNullOrWhiteSpace(sellerId))
            return Challenge();

        var items = await repo.GetBySellerAsync(
            sellerId);

        var orderNumbers = new Dictionary<string, string>();
        var paidOrderIds = new HashSet<string>();
        foreach (var orderId in items.Select(item => item.OrderId).Distinct())
        {
            var order = await repo.GetAsync(orderId);
            if (order?.PaymentStatus == PaymentStatus.Paid)
            {
                paidOrderIds.Add(orderId);
                orderNumbers[orderId] = order.OrderNumber;
            }
        }

        items = items.Where(item => paidOrderIds.Contains(item.OrderId)).ToList();

        ViewBag.OrderNumbers = orderNumbers;

        return View(items);
    }

    // SELLER UPDATES AN ORDER ITEM
    // POST: /Orders/UpdateFulfillment
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Seller")]
    public async Task<IActionResult> UpdateFulfillment(
        string itemId,
        FulfillmentStatus newStatus)
    {
        var sellerId = User.GetUserId();

        if (string.IsNullOrWhiteSpace(sellerId))
            return Challenge();

        if (string.IsNullOrWhiteSpace(itemId))
            return BadRequest("Order item ID is required.");

        if (!Enum.IsDefined(newStatus))
            return BadRequest("Invalid fulfillment status.");

        var updated = await repo.UpdateFulfillmentAsync(
            itemId,
            sellerId,
            newStatus);

        if (!updated)
        {
            TempData["Error"] =
                "Unable to update this item. " +
                "Check its payment status, ownership, " +
                "or current fulfillment status.";
        }
        else
        {
            TempData["Success"] =
                "Fulfillment status updated successfully.";
        }

        return RedirectToAction(nameof(Seller));
    }
}
