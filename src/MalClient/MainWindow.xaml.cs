using MalClient.Core;
using MalClient.Core.Auth;
using MalClient.Pages;
using MalClient.Services;
using MalClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace MalClient;

public sealed partial class MainWindow : Window
{
    public static MainWindow Instance { get; private set; } = null!;

    private CancellationTokenSource? _signInCts;

    public MainWindow()
    {
        Instance = this;
        InitializeComponent();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1500, 950));
        Details.CloseRequested += (_, _) => CloseDetails();
        SetUpHistoryShortcuts();
        _ = StartAsync();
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
        if (AppServices.Auth is not { } auth)
        {
            ShowLogin(
                "No MyAnimeList Client ID is set up yet.\n\n" +
                "Create a file named ClientId.txt next to MalClient.exe containing your Client ID " +
                "(from myanimelist.net/apiconfig), then restart the app. See the README for details.");
            SignInButton.Visibility = Visibility.Collapsed;
            return;
        }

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
        AppServices.Store.Clear();
        CloseDetails();
        ContentFrame.Content = null;
        ContentFrame.BackStack.Clear();
        ShowLogin(message);
    }

    private async Task ShowShellAsync()
    {
        LoginPanel.Visibility = Visibility.Collapsed;
        Nav.Visibility = Visibility.Visible;

        try
        {
            AppServices.UserName = (await AppServices.RequireApi().GetMyUserAsync(CancellationToken.None)).Name;
        }
        catch (Exception ex)
        {
            if (ex is NotSignedInException) { HandleError(ex); return; }
            // Not fatal: the list page just won't show the user name.
        }

        Nav.SelectedItem = Nav.MenuItems[0];
        Navigate("list");
    }

    // ---- Navigation ----

    private void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked)
            ContentFrame.Navigate(typeof(SettingsPage));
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

    // ---- Errors ----

    public void HandleError(Exception ex, string? title = null)
    {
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
