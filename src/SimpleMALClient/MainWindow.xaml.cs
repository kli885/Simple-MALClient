using SimpleMALClient.Core;
using SimpleMALClient.Core.Auth;
using SimpleMALClient.Core.Models;
using SimpleMALClient.Pages;
using SimpleMALClient.Services;
using SimpleMALClient.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Velopack;
using Windows.System;

namespace SimpleMALClient;

public sealed partial class MainWindow : Window
{
    public static MainWindow Instance { get; private set; } = null!;

    private CancellationTokenSource? _signInCts;

    public MainWindow()
    {
        InitializeComponent();
        Instance = this; // only now: App shows errors in this window, which needs its controls
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1500, 950));
        ((FrameworkElement)Content).Loaded += (_, _) =>
        {
            SetMinimumSize();
            Content.XamlRoot.Changed += (_, _) => SetMinimumSize(); // e.g. moved to a screen with another scale
        };
        Details.CloseRequested += (_, _) => CloseDetails();
        SetUpHistoryShortcuts();
        Closed += (_, _) =>
        {
            Details.Clear(); // stops any opening or ending that's playing
            QuietWaitContext.WindowClosed();
        };

        // These can come from any thread. Unlike DispatcherQueue, this does nothing once the window has closed.
        var ui = SynchronizationContext.Current!;
        AppServices.Connection.Changed += (_, _) => ui.Post(_ => UpdateOfflineBar(), null);
        AppServices.Connection.NetworkBack += (_, _) => ui.Post(async _ =>
        {
            await Task.Delay(1500); // Windows says so slightly before requests start working
            if (!AppServices.Connection.IsReachable) await ReconnectAsync();
        }, null);
        _ = StartAsync();
        _ = CheckForUpdateAsync();
    }

    // The smallest the window can be made. Narrow enough for half of a 1920 pixel wide screen at 125%.
    private const double MinWindowWidth = 760;
    private const double MinWindowHeight = 500;

    private void SetMinimumSize()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter) return; // full screen
        // Windows wants real pixels; the sizes in XAML are before the screen's scale (like CSS pixels).
        var scale = Content.XamlRoot.RasterizationScale;
        var (width, height) = ((int)(MinWindowWidth * scale), (int)(MinWindowHeight * scale));
        if (presenter.PreferredMinimumWidth != width) presenter.PreferredMinimumWidth = width;
        if (presenter.PreferredMinimumHeight != height) presenter.PreferredMinimumHeight = height;
    }

    /// <summary>Mouse buttons 4/5 and Alt+Left/Right go back and forward through the details panel's history.</summary>
    private void SetUpHistoryShortcuts()
    {
        var root = (UIElement)Content;

        // handledEventsToo: buttons, cards and scroll viewers swallow PointerPressed, but we still want 4/5 over them.
        root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            var props = e.GetCurrentPoint(root).Properties;
            if (props.IsXButton1Pressed) e.Handled = DetailsHistory(back: true);
            else if (props.IsXButton2Pressed) e.Handled = DetailsHistory(back: false);
        }), handledEventsToo: true);

        // A focused card's grid uses the arrow keys itself, even with Alt held, so the shortcuts below never
        // see them. The "preview" event reaches the window before the grid.
        root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape && _fullScreenFor is not null)
            {
                LeaveFullScreen();
                e.Handled = true;
                return;
            }
            if (e.KeyStatus.IsMenuKeyDown && e.Key is (VirtualKey.Left or VirtualKey.Right))
                e.Handled = DetailsHistory(back: e.Key == VirtualKey.Left);
        };

        // Otherwise WinUI shows "Alt+Left" as a tooltip for the whole window.
        root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        AddAccelerator(root, VirtualKey.Left, VirtualKeyModifiers.Menu, back: true);
        AddAccelerator(root, VirtualKey.Right, VirtualKeyModifiers.Menu, back: false);
        AddAccelerator(root, VirtualKey.GoBack, VirtualKeyModifiers.None, back: true);       // keyboards with a Back key
        AddAccelerator(root, VirtualKey.GoForward, VirtualKeyModifiers.None, back: false);
    }

    private void AddAccelerator(UIElement root, VirtualKey key, VirtualKeyModifiers modifiers, bool back)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, e) => e.Handled = DetailsHistory(back);
        root.KeyboardAccelerators.Add(accelerator);
    }

    /// <summary>Returns true if the panel actually moved.</summary>
    private bool DetailsHistory(bool back)
    {
        if (Details.Visibility != Visibility.Visible) return false;
        if (back ? !Details.CanGoBack : !Details.CanGoForward) return false;
        if (back) Details.GoBack(); else Details.GoForward();
        return true;
    }

    private async Task StartAsync()
    {
        var auth = AppServices.Auth!; // set by AppServices.Initialize before this window is created
        auth.LoadSavedTokens();
        if (auth.IsSignedIn)
            await ShowShellAsync();
        else
            ShowLogin(null);
    }

    // ---- Sign in / out ----

    private void ShowLogin(string? message)
    {
        Nav.Visibility = Visibility.Collapsed;
        LoginPanel.Visibility = Visibility.Visible;
        LoginMessage.Text = message ??
            "Sign in to see and edit your anime list. Your browser will open MyAnimeList's login page; " +
            "your password is never seen by this app.";
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        if (AppServices.Auth is not { } auth) return;

        _signInCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        SignInButton.IsEnabled = false;
        CancelSignInButton.Visibility = Visibility.Visible;
        SignInProgress.IsActive = true;
        LoginError.Text = "";
        LoginMessage.Text = "Finish signing in in your browser…";
        try
        {
            await auth.SignInAsync(_signInCts.Token);
            Activate();
            await ShowShellAsync();
        }
        catch (OperationCanceledException)
        {
            LoginMessage.Text = "Sign-in was cancelled.";
        }
        catch (Exception ex)
        {
            LoginMessage.Text = "";
            LoginError.Text = ex.Message;
        }
        finally
        {
            SignInButton.IsEnabled = true;
            CancelSignInButton.Visibility = Visibility.Collapsed;
            SignInProgress.IsActive = false;
            _signInCts = null;
        }
    }

    private void CancelSignIn_Click(object sender, RoutedEventArgs e) => _signInCts?.Cancel();

    public void SignOut(string? message = null)
    {
        AppServices.Auth?.SignOut();
        AppServices.UserName = null;
        AppServices.ListPosters.Stop(); // before the lists are cleared, or it would load them again
        AppServices.Store.Clear();
        _ = AppServices.Cache.ClearAsync();
        _ = AppServices.Posters.ClearAsync();
        CloseDetails();
        ContentFrame.Content = null;
        ContentFrame.BackStack.Clear();
        ShowLogin(message);
    }

    private async Task ShowShellAsync()
    {
        LoginPanel.Visibility = Visibility.Collapsed;
        Nav.Visibility = Visibility.Visible;

        AppServices.UserName = (await AppServices.Cache.ReadAsync<MalUser>("user"))?.Data.Name;
        Nav.SelectedItem = Nav.MenuItems[0];
        Navigate("list");
        AppServices.ListPosters.Start();
        await RefreshUserNameAsync(); // alongside the list, which doesn't need to wait for it
    }

    private async Task RefreshUserNameAsync()
    {
        var generation = AppServices.Cache.Generation;
        try
        {
            var user = await AppServices.RequireApi().GetMyUserAsync(CancellationToken.None);
            if (AppServices.Auth is not { IsSignedIn: true }) return; // signed out meanwhile
            _ = AppServices.Cache.Write("user", user, generation);
            AppServices.UserName = user.Name;
            (ContentFrame.Content as MyListPage)?.UpdateHeader();
        }
        catch (Exception ex)
        {
            // Otherwise not fatal: the list page just won't show the user name.
            if (ex is NotSignedInException) HandleError(ex);
        }
    }

    // ---- Navigation ----

    private void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked)
        {
            CloseDetails(); // it has nothing to do with the settings
            ContentFrame.Navigate(typeof(SettingsPage));
        }
        else if (args.InvokedItemContainer?.Tag is string tag)
            Navigate(tag);
    }

    private void Navigate(string tag)
    {
        ErrorBar.IsOpen = false;
        switch (tag)
        {
            case "list":
                ContentFrame.Navigate(typeof(MyListPage), MediaKind.Anime);
                break;
            case "search":
                ContentFrame.Navigate(typeof(BrowsePage), new BrowseRequest(BrowseKind.Search));
                break;
            case "seasonal":
                ContentFrame.Navigate(typeof(BrowsePage), new BrowseRequest(BrowseKind.Seasonal));
                break;
            case "suggestions":
                ContentFrame.Navigate(typeof(BrowsePage), new BrowseRequest(BrowseKind.Suggestions));
                break;
            case "top":
                ContentFrame.Navigate(typeof(BrowsePage), new BrowseRequest(BrowseKind.Ranking));
                break;
            case "calendar":
                ContentFrame.Navigate(typeof(CalendarPage));
                break;
            case "manga":
                ContentFrame.Navigate(typeof(MyListPage), MediaKind.Manga);
                break;
        }
    }

    // ---- Details panel ----

    public void ShowDetails(MediaItem item)
    {
        Details.Visibility = Visibility.Visible;
        Details.Show(item);
    }

    public void CloseDetails()
    {
        Details.Clear();
        Details.Visibility = Visibility.Collapsed;
    }

    // ---- Full screen video ----

    /// <summary>The small player the full screen one stands in for, while there is one.</summary>
    private MediaPlayerElement? _fullScreenFor;

    /// <summary>Carries on with a small player's video in one that covers the whole screen.</summary>
    /// <remarks>WinUI's own IsFullWindow does nothing in a desktop app.</remarks>
    public void ShowFullScreen(MediaPlayerElement small)
    {
        if (_fullScreenFor is not null || small.MediaPlayer is not { } player) return;
        _fullScreenFor = small;
        small.SetMediaPlayer(null); // a player can only be shown in one place at a time
        FullScreenVideo.SetMediaPlayer(player);
        FullScreenLayer.Visibility = Visibility.Visible;
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        LeaveFullScreenButton.Focus(FocusState.Programmatic); // so Esc, Enter and Space work straight away
    }

    public void LeaveFullScreen()
    {
        if (_fullScreenFor is not { } small) return;
        _fullScreenFor = null;
        var player = FullScreenVideo.MediaPlayer;
        FullScreenVideo.SetMediaPlayer(null);
        FullScreenLayer.Visibility = Visibility.Collapsed;
        AppWindow.SetPresenter(AppWindowPresenterKind.Default);
        SetMinimumSize();
        small.SetMediaPlayer(player);
    }

    private void LeaveFullScreen_Click(object sender, RoutedEventArgs e) => LeaveFullScreen();

    private void FullScreenVideo_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => LeaveFullScreen();

    // ---- Offline ----

    private void UpdateOfflineBar()
    {
        var offline = !AppServices.Connection.IsReachable;
        if (offline)
        {
            OfflineBar.Title = ConnectionMonitor.HasNetwork ? "Can't reach MyAnimeList" : "You're offline";
            OfflineBar.Message = "Pages you've opened before show their saved copy, which may be out of date. " +
                                 "Changes to your list can't be saved for now.";
        }
        else
        {
            AppServices.ListPosters.Update(); // carry on with any it couldn't download
        }
        OfflineBar.IsOpen = offline;
        (ContentFrame.Content as IRefreshable)?.UpdateAge();
    }

    private async void Retry_Click(object sender, RoutedEventArgs e) => await ReconnectAsync();

    private bool _reconnecting;

    /// <summary>Tries MyAnimeList again and, if it answers, brings what's on screen up to date.</summary>
    private async Task ReconnectAsync()
    {
        if (_reconnecting || AppServices.Auth is not { IsSignedIn: true }) return;
        _reconnecting = true;
        RetryButton.IsEnabled = false;
        try
        {
            await RefreshUserNameAsync();
            if (!AppServices.Connection.IsReachable) return;
            Details.ReloadIfNotCurrent();
            if (ContentFrame.Content is IRefreshable page) await page.RefreshAsync();
        }
        finally
        {
            _reconnecting = false;
            RetryButton.IsEnabled = true;
        }
    }

    // ---- Updates ----

    private VelopackAsset? _update;

    private async Task CheckForUpdateAsync()
    {
        _update = await Updater.DownloadAsync();
        if (_update is null) return;
        UpdateBar.Title = $"Version {_update.Version} is ready";
        UpdateBar.IsOpen = true;
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Updater.InstallAfterClosing(_update!);
            Close();
        }
        catch (Exception ex)
        {
            HandleError(ex, "Couldn't install the update");
        }
    }

    // ---- Errors ----

    /// <param name="isEdit">The user was changing something, so say that it failed even if the offline bar is showing.</param>
    public void HandleError(Exception ex, string? title = null, bool isEdit = false)
    {
        if (ConnectionMonitor.IsConnectionFailure(ex))
        {
            AppServices.Connection.Report(false);
            if (!isEdit) return; // the offline bar says it all
        }
        if (ex is NotSignedInException)
        {
            SignOut(ex.Message);
            return;
        }
        ErrorBar.Title = title ?? "Something went wrong";
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
