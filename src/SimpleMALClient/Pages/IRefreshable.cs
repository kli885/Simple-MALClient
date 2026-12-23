namespace SimpleMALClient.Pages;

/// <summary>A page whose content can be downloaded again on request.</summary>
public interface IRefreshable
{
    /// <summary>Downloads the current content again. What's on screen stays if that fails.</summary>
    Task RefreshAsync();

    /// <summary>Shows or hides how old the content is, after going offline or coming back.</summary>
    void UpdateAge();
}
