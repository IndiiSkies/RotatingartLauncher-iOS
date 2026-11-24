using Foundation;
using UIKit;
using UniformTypeIdentifiers;

namespace RotatingArtLauncher;

internal sealed class LibraryViewController : UITableViewController
{
    private IReadOnlyList<GameEntry> games = [];
    private UIDocumentPickerViewController? picker;
    private bool busy;
    private static string LauncherTitle => NSBundle.MainBundle.InfoDictionary?["CFBundleDisplayName"]?.ToString() ?? "Ather2D";

    public LibraryViewController() : base(UITableViewStyle.InsetGrouped) { }

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Title = LauncherTitle;
        NavigationController!.NavigationBar.PrefersLargeTitles = true;
        NavigationItem.RightBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Add, (_, _) => PickFolder());
        NavigationItem.RightBarButtonItem.AccessibilityLabel = "Import game folder";
        NavigationItem.LeftBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Refresh, (_, _) => RefreshLibrary());
        NavigationItem.LeftBarButtonItem.AccessibilityLabel = "Refresh library";
        var info = UIButton.FromType(UIButtonType.InfoLight);
        info.AccessibilityLabel = "About " + LauncherTitle;
        info.TranslatesAutoresizingMaskIntoConstraints = false;
        info.BackgroundColor = UIColor.SecondarySystemBackground;
        info.Layer.CornerRadius = 24;
        info.TouchUpInside += (_, _) => NavigationController?.PushViewController(new AboutViewController(), true);
        TableView.AddSubview(info);
        NSLayoutConstraint.ActivateConstraints([
            info.WidthAnchor.ConstraintEqualTo(48), info.HeightAnchor.ConstraintEqualTo(48),
            info.TrailingAnchor.ConstraintEqualTo(TableView.FrameLayoutGuide.TrailingAnchor, -20),
            info.BottomAnchor.ConstraintEqualTo(TableView.FrameLayoutGuide.BottomAnchor, -24)
        ]);
        AppAnalytics.Track("app_open");
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        Reload();
    }

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if (GameLibrary.HasBundledGamesToInstall())
            RefreshLibrary();
    }

    private async void RefreshLibrary()
    {
        if (busy)
            return;
        if (!GameLibrary.HasBundledGamesToInstall())
        {
            Reload();
            return;
        }

        SetBusy(true);
        Title = "Preparing games…";
        try
        {
            await Task.Run(GameLibrary.InstallBundledGames);
        }
        catch (Exception error)
        {
            ShowMessage("Couldn’t prepare bundled games", error.Message);
        }
        finally
        {
            SetBusy(false);
        }
        Reload();
    }

    public override nint RowsInSection(UITableView tableView, nint section) => games.Count;

    public override UITableViewCell GetCell(UITableView tableView, NSIndexPath indexPath)
    {
        const string identifier = "game";
        var cell = tableView.DequeueReusableCell(identifier) ??
            new UITableViewCell(UITableViewCellStyle.Default, identifier);
        var game = games[indexPath.Row];
        using var content = cell.DefaultContentConfiguration;
        content.Text = game.Title;
        var folderName = Path.GetFileName(Path.GetDirectoryName(game.AssemblyPath));
        if (folderName != game.Title)
            content.SecondaryText = folderName;
        content.Image = UIImage.GetSystemImage("gamecontroller");
        cell.ContentConfiguration = content;
        cell.Accessory = UITableViewCellAccessory.DisclosureIndicator;
        return cell;
    }

    public override void RowSelected(UITableView tableView, NSIndexPath indexPath)
    {
        tableView.DeselectRow(indexPath, true);
        if (busy)
            return;

        var game = games[indexPath.Row];
        var prepared = TModLoaderCompatibility.IsPrepared(game.AssemblyPath);
        var dataFolder = Path.GetFileName(TModLoaderCompatibility.SaveDirectory(game.AssemblyPath));
        var dataLocation = $"Files → On My iPhone → {NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleDisplayName")} → {dataFolder}";
        var sheet = UIAlertController.Create(game.Title, prepared ? dataLocation : Path.GetFileName(game.AssemblyPath),
            UIAlertControllerStyle.Alert);
        sheet.AddAction(UIAlertAction.Create("Cancel", UIAlertActionStyle.Cancel, null));
        if (prepared)
            sheet.AddAction(UIAlertAction.Create("Import Mods", UIAlertActionStyle.Default, _ => PickMods(game)));
        sheet.AddAction(UIAlertAction.Create("Controls", UIAlertActionStyle.Default, _ =>
        {
            try
            {
                NavigationController?.PushViewController(new ControlsViewController(InputProfile.Load(game), game.UsesTerrariaDisplaySettings,
                    TModLoaderCompatibility.IsLauncherGame(game.AssemblyPath)), true);
            }
            catch (IOException error)
            {
                ShowMessage("Couldn’t open controls", error.Message);
            }
        }));
        sheet.AddAction(UIAlertAction.Create("Play", UIAlertActionStyle.Default, _ =>
        {
            SetBusy(true);
            if (game.UsesTerrariaDisplaySettings)
                View?.Window?.WindowScene?.RequestGeometryUpdate(
                    new UIWindowSceneGeometryPreferencesIOS(UIInterfaceOrientationMask.Landscape),
                    error => Console.Error.WriteLine(error.LocalizedDescription));
            // Let UIKit dismiss the confirmation before SDL takes over the main thread.
            NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(400), _ => Launch(game));
        }));
        PresentViewController(sheet, true, null);
    }

    private void Launch(GameEntry game)
    {
        AppAnalytics.Track("game_launch");
        var window = View?.Window;
        string? messageTitle = null;
        string? message = null;
        try
        {
            var result = GameRuntime.Run(game, InputProfile.Load(game));
            Console.WriteLine($"RAL: {game.Title} exited with code {result}");
            if (result != 0)
            {
                messageTitle = game.Title;
                message = $"The game exited with code {result}.";
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            messageTitle = $"{game.Title} stopped";
            message = error.GetBaseException().Message;
        }
        finally
        {
            window?.MakeKeyAndVisible();
            SetBusy(false);
        }
        if (message is not null)
            ShowMessage(messageTitle!, message);
    }

    private void PickFolder()
    {
        picker = new UIDocumentPickerViewController([UTTypes.Folder], asCopy: false);
        picker.DidPickDocumentAtUrls += async (_, selection) =>
        {
            picker = null;
            if (selection.Urls.FirstOrDefault() is not { } url)
                return;

            SetBusy(true);
            try
            {
                await Task.Run(() => GameLibrary.Import(url));
                Reload();
            }
            catch (Exception error)
            {
                ShowMessage("Couldn’t import folder", error.Message);
            }
            finally
            {
                SetBusy(false);
            }
        };
        picker.WasCancelled += (_, _) => picker = null;
        PresentViewController(picker, true, null);
    }

    private void PickMods(GameEntry game)
    {
        var modType = UTType.CreateFromIdentifier("org.tmodloader.tmod") ?? UTTypes.Data;
        picker = new UIDocumentPickerViewController([modType], asCopy: false) { AllowsMultipleSelection = true };
        picker.DidPickDocumentAtUrls += async (_, selection) =>
        {
            picker = null;
            var urls = selection.Urls;
            if (urls.Length == 0)
                return;

            SetBusy(true);
            string[] failures;
            try
            {
                failures = await Task.Run(() =>
                {
                    var errors = new List<string>();
                    foreach (var url in urls)
                    {
                        try
                        {
                            GameLibrary.ImportMod(url, game.AssemblyPath);
                        }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                        {
                            errors.Add($"{url.LastPathComponent}: {error.Message}");
                        }
                    }
                    return errors.ToArray();
                });
            }
            finally
            {
                SetBusy(false);
            }
            var imported = urls.Length - failures.Length;
            var message = imported == 0 ? "" : TModLoaderCompatibility.IsLegacy(game.AssemblyPath)
                ? "Enable imported mods in the legacy game’s Mods menu."
                : "Enable imported mods in tModLoader’s Workshop → Manage Mods.";
            ShowMessage($"Imported {imported} of {urls.Length} mods", string.Join("\n",
                new[] { message }.Concat(failures).Where(line => line.Length > 0)));
        };
        picker.WasCancelled += (_, _) => picker = null;
        PresentViewController(picker, true, null);
    }

    private void Reload()
    {
        try
        {
            games = GameLibrary.Read();
        }
        catch (IOException error)
        {
            ShowMessage("Couldn’t open library", error.Message);
        }

        TableView.BackgroundView = games.Count == 0
            ? new UILabel
            {
                Text = "Tap + to import a game folder.\nKeep the executable and its content together.",
                TextColor = UIColor.SecondaryLabel,
                TextAlignment = UITextAlignment.Center,
                Lines = 0
            }
            : null;
        TableView.ReloadData();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        NavigationItem.RightBarButtonItem!.Enabled = !value;
        NavigationItem.LeftBarButtonItem!.Enabled = !value;
        Title = value ? "Please wait…" : LauncherTitle;
    }

    private void ShowMessage(string title, string text)
    {
        var alert = UIAlertController.Create(title, text, UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create("OK", UIAlertActionStyle.Default, null));
        PresentViewController(alert, true, null);
    }
}
