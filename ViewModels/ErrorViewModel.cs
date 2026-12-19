namespace PolyglotShop.ViewModels;

public class ErrorViewModel
{
    public int StatusCode { get; set; } = 500;
    public string BadgeText { get; set; } = "Server Error";
    public string BadgeCssClass { get; set; } = "t-pill-rose";
    public string IconClass { get; set; } = "bi-exclamation-octagon-fill";
    public string Title { get; set; } = "Something Went Wrong";
    public string Message { get; set; } = "An unexpected error occurred while processing your request.";
    public string? OriginalPath { get; set; }
    public string? RequestId { get; set; }
}
