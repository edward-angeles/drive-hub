using System.ComponentModel.DataAnnotations;

namespace DriveHub.Models;

public enum UserRole
{
    Buyer,
    Seller
}

// Profile stored for each Firebase account.
// The Firestore document id is the Firebase uid. CarPart.SellerId,
// cart ownership, and order ownership all store this same uid.
public class ApplicationUser
{
    public string Id { get; set; } = "";

    [Required(ErrorMessage = "Full name is required")]
    [StringLength(60, MinimumLength = 2, ErrorMessage = "Full name must be between 2 and 60 characters")]
    [Display(Name = "Full Name")]
    public string FullName { get; set; } = "";

    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Invalid email address")]
    [StringLength(60, ErrorMessage = "Email cannot be longer than 60 characters")]
    [Display(Name = "Email Address")]
    public string Email { get; set; } = "";

    // Unset until registration. The account has no role before the user chooses Buyer or Seller.
    [Required(ErrorMessage = "Choose Buyer or Seller")]
    [Display(Name = "Role")]
    public UserRole? Role { get; set; }

    public string PhotoUrl { get; set; } = "";

    public string PhotoPath { get; set; } = "";
}
