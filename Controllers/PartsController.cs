using DriveHub.Models;
using DriveHub.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace DriveHub.Controllers;

public class PartsController(
    PartRepository repo,
    VehicleApiService vehicleApi,
    FirebaseStorageService storage) : Controller
{
    private const long MaxListingUploadBytes = 32 * 1024 * 1024;

    // PUBLIC MARKETPLACE
    public async Task<IActionResult> Index(
        string? search,
        PartType? category,
        int? vehicleYear,
        int? vehicleMakeId,
        int? vehicleModelId,
        PartCondition? condition,
        decimal? price)
    {
        var parts = await repo.GetMarketplaceAsync(
            search,
            category,
            vehicleYear,
            vehicleMakeId,
            vehicleModelId,
            condition,
            price);

        ViewBag.Search = search;
        ViewBag.Category = category;
        ViewBag.VehicleYear = vehicleYear;
        ViewBag.VehicleMakeId = vehicleMakeId;
        ViewBag.VehicleModelId = vehicleModelId;
        ViewBag.Condition = condition;
        ViewBag.Price = price;
        ViewBag.ListingLimit = PartRepository.MarketplaceLimit;

        return View(parts);
    }

    // PUBLIC PART DETAILS
    public async Task<IActionResult> Details(string id)
    {
        var part = await repo.GetAsync(id);

       if (part == null)
            return NotFound();

        return View(part);
    }

    // SELLER DASHBOARD
    [Authorize(Roles = "Seller")]
    public async Task<IActionResult> Manage(
        string? search,
        PartType? category,
        string? stock)
    {
        var sellerId = GetSellerId();

        if (sellerId == null)
            return Forbid();

        var allParts = await repo.GetBySellerAsync(sellerId);

        ViewBag.TotalParts = allParts.Count;

        ViewBag.InventoryValue = allParts.Sum(
            part => part.Price * part.Quantity);

        ViewBag.LowStock = allParts.Count(
            part => part.Quantity > 0 &&
                    part.Quantity <= 5);

        ViewBag.OutOfStock = allParts.Count(
            part => part.Quantity == 0);

        var parts = allParts.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            parts = parts.Where(part =>
                part.Name.Contains(
                    search,
                    StringComparison.OrdinalIgnoreCase) ||
                part.Manufacturer.Contains(
                    search,
                    StringComparison.OrdinalIgnoreCase) ||
                part.PartNumber.Contains(
                    search,
                    StringComparison.OrdinalIgnoreCase)
            );
        }

        if (category.HasValue)
        {
            parts = parts.Where(part =>
                part.Category == category.Value);
        }

        if (stock == "low")
        {
            parts = parts.Where(part =>
                part.Quantity > 0 &&
                part.Quantity <= 5);
        }
        else if (stock == "out")
        {
            parts = parts.Where(part =>
                part.Quantity == 0);
        }
        else if (stock == "available")
        {
            parts = parts.Where(part =>
                part.Quantity > 0);
        }

        ViewBag.Search = search;
        ViewBag.Category = category;
        ViewBag.Stock = stock;

        return View(parts.ToList());
    }

    [Authorize(Roles = "Seller")]
    public async Task<IActionResult> Products()
    {
        var sellerId = GetSellerId();

        if (sellerId == null)
            return Forbid();

        var parts = await repo.GetBySellerAsync(sellerId);
        return View(parts);
    }

    // CREATE - GET
    [Authorize(Roles = "Seller")]
    [HttpGet]
    public IActionResult Create()
    {
        return View(new CarPart());
    }

    // CREATE - POST
    [Authorize(Roles = "Seller")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxListingUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxListingUploadBytes)]
    public async Task<IActionResult> Create(
        [Bind("Name,Manufacturer,PartNumber,Category,Condition,Grade,QualityScore,Price,Quantity,WarrantyMonths,MileageKm,Description,VehicleYear,VehicleMakeId,VehicleModelId")]
        CarPart part,
        List<IFormFile>? images,
        List<string>? imageOrder)
    {
        var sellerId = GetSellerId();

        if (sellerId == null)
            return Forbid();

        var files = ListingImages.UsableFiles(images);
        var arranged = ListingImages.TryArrange(
            Array.Empty<string>(),
            files,
            imageOrder,
            null,
            out var slots,
            out var imageError);

        if (!arranged && imageError != null)
            ModelState.AddModelError(string.Empty, imageError);

        if (!ModelState.IsValid || !await ValidateVehicleAsync(part))
            return View(part);

        part.Id = repo.NewId();
        var uploaded = new List<StoredImage>();

        try
        {
            uploaded = await UploadSlotsAsync(part.Id, files, slots);
            ApplyImages(part, null, slots, uploaded);

            await repo.AddForSellerAsync(part, sellerId);
        }
        catch (Exception)
        {
            await storage.DeleteAsync(uploaded.Select(item => item.Path));
            ModelState.AddModelError(
                string.Empty,
                "The images could not be saved. Please try again.");
            part.ImageUrls = new List<string>();
            part.ImagePaths = new List<string>();
            return View(part);
        }

        TempData["Success"] = "The product was added.";
        return RedirectToAction(nameof(Manage));
    }

    // EDIT - GET
    [Authorize(Roles = "Seller")]
    [HttpGet]
    public async Task<IActionResult> Edit(string id)
    {
        var sellerId = GetSellerId();

        if (sellerId == null)
            return Forbid();

        var part = await repo.GetAsync(id);

        if (part == null)
            return NotFound();

        if (part.SellerId != sellerId)
            return Forbid();

        return View(part);
    }

    // EDIT - POST
    [Authorize(Roles = "Seller")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxListingUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxListingUploadBytes)]
    public async Task<IActionResult> Edit(
        string id,
        [Bind("Name,Manufacturer,PartNumber,Category,Condition,Grade,QualityScore,Price,Quantity,WarrantyMonths,MileageKm,Description,VehicleYear,VehicleMakeId,VehicleModelId")]
        CarPart part,
        List<IFormFile>? images,
        List<string>? imageOrder,
        List<string>? keptPaths)
    {
        var sellerId = GetSellerId();

        if (sellerId == null)
            return Forbid();

        part.Id = id;

        var existing = await repo.GetAsync(id);

        if (existing == null)
            return NotFound();

        if (existing.SellerId != sellerId)
            return Forbid();

        var files = ListingImages.UsableFiles(images);
        var arranged = ListingImages.TryArrange(
            existing.ImagePaths,
            files,
            imageOrder,
            keptPaths,
            out var slots,
            out var imageError);

        if (!arranged && imageError != null)
            ModelState.AddModelError(string.Empty, imageError);

        if (!ModelState.IsValid || !await ValidateVehicleAsync(part))
        {
            RestoreKeptImages(part, existing, arranged ? slots : null);
            return View(part);
        }

        var uploaded = new List<StoredImage>();

        try
        {
            uploaded = await UploadSlotsAsync(part.Id, files, slots);
            ApplyImages(part, existing, slots, uploaded);

            var updated = await repo.UpdateForSellerAsync(part, sellerId);

            if (!updated)
            {
                await storage.DeleteAsync(uploaded.Select(item => item.Path));
                return NotFound();
            }
        }
        catch (Exception)
        {
            await storage.DeleteAsync(uploaded.Select(item => item.Path));
            ModelState.AddModelError(
                string.Empty,
                "The images could not be saved. Please try again.");
            RestoreKeptImages(part, existing, null);
            return View(part);
        }

        var removed = existing.ImagePaths
            .Where(path => !part.ImagePaths.Contains(path))
            .ToList();

        try
        {
            await storage.DeleteAsync(removed);
        }
        catch (Exception)
        {
        }

        return RedirectToAction(nameof(Manage));
    }

    // DELETE - GET
    [Authorize(Roles = "Seller")]
    [HttpGet]
    public async Task<IActionResult> Delete(string id)
    {
        var sellerId = GetSellerId();

        if (sellerId == null)
            return Forbid();

        var part = await repo.GetAsync(id);

        if (part == null)
            return NotFound();

        if (part.SellerId != sellerId)
            return Forbid();

        return View(part);
    }

    // DELETE - POST
    [Authorize(Roles = "Seller")]
    [HttpPost]
    [ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(
        string id)
    {
        var sellerId = GetSellerId();

        if (sellerId == null)
            return Forbid();

        var part = await repo.GetAsync(id);

        if (part == null)
            return NotFound();

        if (part.SellerId != sellerId)
            return Forbid();

        var deleted = await repo.DeleteForSellerAsync(
            id,
            sellerId);

        if (!deleted)
            return NotFound();

        try
        {
            await storage.DeleteAsync(part.ImagePaths);
        }
        catch (Exception)
        {
        }

        return RedirectToAction(nameof(Manage));
    }

    private async Task<List<StoredImage>> UploadSlotsAsync(
        string partId,
        IReadOnlyList<IFormFile> files,
        IReadOnlyList<ListingImages.Slot> slots)
    {
        var uploaded = new List<StoredImage>();
        var seen = new HashSet<int>();

        foreach (var slot in slots)
        {
            if (slot.FileIndex is not int index || !seen.Add(index))
                continue;

            uploaded.Add(await storage.UploadListingImageAsync(
                partId,
                files[index]));
        }

        return uploaded;
    }

    private static void ApplyImages(
        CarPart part,
        CarPart? existing,
        IReadOnlyList<ListingImages.Slot> slots,
        IReadOnlyList<StoredImage> uploaded)
    {
        var urlsByPath = new Dictionary<string, string>(StringComparer.Ordinal);

        if (existing != null)
        {
            for (var i = 0;
                i < existing.ImagePaths.Count && i < existing.ImageUrls.Count;
                i++)
            {
                urlsByPath[existing.ImagePaths[i]] = existing.ImageUrls[i];
            }
        }

        var uploadedByIndex = new Dictionary<int, StoredImage>();
        var cursor = 0;

        foreach (var slot in slots)
        {
            if (slot.FileIndex is not int index ||
                uploadedByIndex.ContainsKey(index))
            {
                continue;
            }

            if (cursor < uploaded.Count)
                uploadedByIndex[index] = uploaded[cursor++];
        }

        part.ImagePaths = new List<string>();
        part.ImageUrls = new List<string>();

        foreach (var slot in slots)
        {
            if (slot.ExistingPath is string path &&
                urlsByPath.TryGetValue(path, out var url))
            {
                part.ImagePaths.Add(path);
                part.ImageUrls.Add(url);
                continue;
            }

            if (slot.FileIndex is int index &&
                uploadedByIndex.TryGetValue(index, out var stored))
            {
                part.ImagePaths.Add(stored.Path);
                part.ImageUrls.Add(stored.Url);
            }
        }
    }

    private static void RestoreKeptImages(
        CarPart part,
        CarPart existing,
        IReadOnlyList<ListingImages.Slot>? slots)
    {
        if (slots == null)
        {
            part.ImagePaths = existing.ImagePaths.ToList();
            part.ImageUrls = existing.ImageUrls.ToList();
            return;
        }

        var urlsByPath = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var i = 0;
            i < existing.ImagePaths.Count && i < existing.ImageUrls.Count;
            i++)
        {
            urlsByPath[existing.ImagePaths[i]] = existing.ImageUrls[i];
        }

        part.ImagePaths = new List<string>();
        part.ImageUrls = new List<string>();

        foreach (var slot in slots)
        {
            if (slot.ExistingPath is string path &&
                urlsByPath.TryGetValue(path, out var url))
            {
                part.ImagePaths.Add(path);
                part.ImageUrls.Add(url);
            }
        }
    }

    // CURRENT AUTHENTICATED SELLER
    private string? GetSellerId()
    {
        return User.FindFirstValue(
            ClaimTypes.NameIdentifier);
    }

    // VALIDATE VEHICLE AGAINST NHTSA
    private async Task<bool> ValidateVehicleAsync(
        CarPart part)
    {
        if (part.VehicleYear == null &&
            part.VehicleMakeId == null &&
            part.VehicleModelId == null)
        {
            part.VehicleMakeName = "";
            part.VehicleModelName = "";
            return true;
        }

        if (part.VehicleYear == null ||
            part.VehicleMakeId == null ||
            part.VehicleModelId == null)
        {
            ModelState.AddModelError(
                "",
                "Select a vehicle year, make, and model.");

            return false;
        }

        if (part.VehicleYear < 1996 ||
            part.VehicleYear > DateTime.UtcNow.Year + 2 ||
            part.VehicleMakeId <= 0 ||
            part.VehicleModelId <= 0)
        {
            ModelState.AddModelError(
                "",
                "Invalid vehicle selection.");

            return false;
        }

        try
        {
            var makes = await vehicleApi.GetMakesAsync();

            var make = makes.FirstOrDefault(
                item => item.MakeId == part.VehicleMakeId);

            if (make == null)
            {
                ModelState.AddModelError(
                    "",
                    "The selected manufacturer was not found.");

                return false;
            }

            var models = await vehicleApi.GetModelsAsync(
                make.MakeId,
                part.VehicleYear.Value);

            var model = models.FirstOrDefault(
                item => item.ModelId == part.VehicleModelId);

            if (model == null)
            {
                ModelState.AddModelError(
                    "",
                    "The selected model is not valid for this vehicle.");

                return false;
            }

            part.VehicleMakeName = make.MakeName;
            part.VehicleModelName = model.ModelName;

            return true;
        }
        catch (HttpRequestException)
        {
            ModelState.AddModelError(
                "",
                "Vehicle service unavailable. Please try again.");

            return false;
        }
        catch (TaskCanceledException)
        {
            ModelState.AddModelError(
                "",
                "Vehicle service timed out. Please try again.");

            return false;
        }
    }
}