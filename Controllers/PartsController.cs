using DriveHub.Models;
using DriveHub.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace DriveHub.Controllers;

public class PartsController(
    PartRepository repo,
    VehicleApiService vehicleApi,
    FirebaseStorageService storage) : Controller
{
    private const long MaxListingUploadBytes = 32 * 1024 * 1024;
    private const string ImageSaveError = "The images could not be saved. Please try again.";

    // PUBLIC MARKETPLACE
    public async Task<IActionResult> Index(
        string? search,
        PartType? category,
        int? vehicleYear,
        int? vehicleMakeId,
        int? vehicleModelId,
        PartCondition? condition,
        decimal? price,
        int? minQuality,
        int page = 1)
    {
        var parts = await repo.GetMarketplaceAsync(
            search,
            category,
            vehicleYear,
            vehicleMakeId,
            vehicleModelId,
            condition,
            price,
            minQuality);

        var pageCount = Math.Max(1, (int)Math.Ceiling(parts.Count / (double)PartRepository.MarketplaceLimit));
        page = Math.Clamp(page, 1, pageCount);

        ViewBag.Search = search;
        ViewBag.Category = category;
        ViewBag.VehicleYear = vehicleYear;
        ViewBag.VehicleMakeId = vehicleMakeId;
        ViewBag.VehicleModelId = vehicleModelId;
        ViewBag.Condition = condition;
        ViewBag.Price = price;
        ViewBag.MinQuality = minQuality;
        ViewBag.Page = page;
        ViewBag.PageCount = pageCount;
        ViewBag.Total = parts.Count;
        ViewBag.ListingLimit = PartRepository.MarketplaceLimit;

        return View(parts.Skip((page - 1) * PartRepository.MarketplaceLimit)
            .Take(PartRepository.MarketplaceLimit).ToList());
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
        var sellerId = User.GetUserId();

        if (sellerId == null)
            return Forbid();

        var allParts = await repo.GetBySellerAsync(sellerId);

        ViewBag.TotalParts = allParts.Count;

        ViewBag.InventoryValue = allParts.Sum(
            part => part.Price * part.Quantity);

        ViewBag.LowStock = allParts.Count(part => part.IsLowStock);

        ViewBag.OutOfStock = allParts.Count(part => part.IsOutOfStock);

        var parts = allParts.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(search))
            parts = parts.Where(part => part.Matches(search));

        if (category.HasValue)
            parts = parts.Where(part => part.Category == category.Value);

        if (stock == "low")
            parts = parts.Where(part => part.IsLowStock);
        else if (stock == "out")
            parts = parts.Where(part => part.IsOutOfStock);
        else if (stock == "available")
            parts = parts.Where(part => part.Quantity > 0);

        ViewBag.Search = search;
        ViewBag.Category = category;
        ViewBag.Stock = stock;

        return View(parts.ToList());
    }

    [Authorize(Roles = "Seller")]
    public async Task<IActionResult> Products()
    {
        var sellerId = User.GetUserId();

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
        [Bind("Name,Manufacturer,PartNumber,Category,Condition,Grade,QualityScore,Price,Quantity,WarrantyMonths,MileageKm,Description,Location,VehicleYear,VehicleMakeId,VehicleModelId")]
        CarPart part,
        List<IFormFile>? images,
        List<string>? imageOrder)
    {
        var sellerId = User.GetUserId();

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
            ModelState.AddModelError(string.Empty, ImageSaveError);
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
        var (denied, part) = await RequireOwnedAsync(id);

        if (denied != null || part == null)
            return denied ?? NotFound();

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
        int? originalQuantity,
        [Bind("Name,Manufacturer,PartNumber,Category,Condition,Grade,QualityScore,Price,Quantity,WarrantyMonths,MileageKm,Description,Location,VehicleYear,VehicleMakeId,VehicleModelId")]
        CarPart part,
        List<IFormFile>? images,
        List<string>? imageOrder,
        List<string>? keptPaths)
    {
        part.Id = id;

        var (denied, existing) = await RequireOwnedAsync(id);

        if (denied != null || existing == null)
            return denied ?? NotFound();

        if (!originalQuantity.HasValue)
            return BadRequest();

        ViewData["OriginalQuantity"] = originalQuantity.Value;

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

            var updated = await repo.UpdateForSellerAsync(part, existing.SellerId, originalQuantity.Value);

            if (updated != PartUpdateResult.Updated)
            {
                await storage.DeleteAsync(uploaded.Select(item => item.Path));
                if (updated == PartUpdateResult.NotFound)
                    return NotFound();
                ModelState.AddModelError(string.Empty, "Stock changed while you were editing. Reload the page and review the current quantity.");
                RestoreKeptImages(part, existing, null);
                return View(part);
            }
        }
        catch (Exception)
        {
            await storage.DeleteAsync(uploaded.Select(item => item.Path));
            ModelState.AddModelError(string.Empty, ImageSaveError);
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
        var (denied, part) = await RequireOwnedAsync(id);

        if (denied != null || part == null)
            return denied ?? NotFound();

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
        var (denied, part) = await RequireOwnedAsync(id);

        if (denied != null || part == null)
            return denied ?? NotFound();

        var deleted = await repo.DeleteForSellerAsync(
            id,
            part.SellerId);

        if (!deleted)
        {
            TempData["Error"] = "This listing cannot be deleted while a checkout is in progress. Try again after checkout finishes or expires.";
            return RedirectToAction(nameof(Manage));
        }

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
        var urlsByPath = existing == null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : UrlsByPath(existing);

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

        var urlsByPath = UrlsByPath(existing);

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

    private async Task<(IActionResult? Denied, CarPart? Part)> RequireOwnedAsync(string id)
    {
        var sellerId = User.GetUserId();

        if (sellerId == null)
            return (Forbid(), null);

        var part = await repo.GetAsync(id);

        if (part == null)
            return (NotFound(), null);

        if (part.SellerId != sellerId)
            return (Forbid(), null);

        return (null, part);
    }

    private static Dictionary<string, string> UrlsByPath(CarPart existing)
    {
        var urlsByPath = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var i = 0;
            i < existing.ImagePaths.Count && i < existing.ImageUrls.Count;
            i++)
        {
            urlsByPath[existing.ImagePaths[i]] = existing.ImageUrls[i];
        }

        return urlsByPath;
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

        if (!VehicleYears.Includes(part.VehicleYear.Value) ||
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
