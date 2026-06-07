namespace Photobooth.Web.Features.Backgrounds;

/// <summary>Resolved at startup: whether matting is enabled AND a model was provisioned.</summary>
public sealed record BackgroundsAvailability(bool Enabled);
