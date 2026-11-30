using Foundation;
using UIKit;

namespace RotatingArtLauncher;

internal sealed class ControlsViewController(InputProfile profile, bool terraria, bool tModLoader) : UITableViewController(UITableViewStyle.InsetGrouped)
{
    private static readonly string[] ModeLabels = ["On-screen controls", "Touch pointer", "Controller right stick", "Render scale", "Graphics backend", "tModLoader performance mode", "Texture memory", "HDR lighting"];
    private static readonly string[] ModeIds = ["Touch", "Pointer", "Stick", "RenderScale", "Renderer", "Performance", "TextureMemory", "HDR"];

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Title = "Controls";
    }

    public override nint NumberOfSections(UITableView tableView) => 3;

    public override nint RowsInSection(UITableView tableView, nint section) => section switch
    {
        0 => tModLoader ? ModeIds.Length : terraria ? 5 : 3,
        1 => InputProfile.TouchBindings.Length,
        _ => InputProfile.ControllerButtons.Length
    };

    public override string TitleForHeader(UITableView tableView, nint section) => section switch
    {
        0 => terraria ? "Input and display" : "Input",
        1 => "Touch bindings",
        _ => "Controller shortcuts"
    };

    public override string? TitleForFooter(UITableView tableView, nint section) => section switch
    {
        1 => "Use SDL key names such as Right Shift, 1, or Tab. Mouse Left, Mouse Right, and Mouse Middle also work.",
        2 => "Shortcuts add keyboard or mouse input alongside the controller’s in-game bindings.",
        _ => null
    };

    public override UITableViewCell GetCell(UITableView tableView, NSIndexPath indexPath)
    {
        const string identifier = "binding";
        var cell = tableView.DequeueReusableCell(identifier) ??
            new UITableViewCell(UITableViewCellStyle.Value1, identifier);
        var (id, label, fallback) = Describe(indexPath);
        using var content = UIListContentConfiguration.ValueCellConfiguration;
        content.Text = label;
        var value = profile.Get(id, fallback);
        content.SecondaryText = value.Length == 0 ? "Unassigned" : value;
        cell.ContentConfiguration = content;
        cell.Accessory = UITableViewCellAccessory.DisclosureIndicator;
        return cell;
    }

    public override void RowSelected(UITableView tableView, NSIndexPath indexPath)
    {
        tableView.DeselectRow(indexPath, true);
        var (id, label, fallback) = Describe(indexPath);
        var alert = UIAlertController.Create(label, null, UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create("Cancel", UIAlertActionStyle.Cancel, null));
        if (indexPath.Section == 0)
        {
            if (id == "TextureMemory")
                alert.Message = "Compress reduces graphics memory on supported Metal devices and may slightly change texture colors. Automatic enables it on supported devices with 4 GB of RAM or less.";
            if (id == "HDR")
                alert.Message = "Automatic preserves brighter world lighting on HDR-capable displays using Metal. The HUD stays at normal brightness. Other displays use SDR. Takes effect next launch.";
            string[] options = id switch
            {
                "Pointer" => ["Tap and drag", "Aim only", "Trackpad"],
                "Stick" => ["In-game binding", "Mouse aim"],
                "RenderScale" => ["Automatic", "50%", "75%", "Native"],
                "Renderer" => ["Automatic", "OpenGL ES"],
                "TextureMemory" => ["Automatic", "Compress", "Full precision"],
                "HDR" => ["Automatic", "Off"],
                _ => ["On", "Off"]
            };
            foreach (var option in options)
                alert.AddAction(UIAlertAction.Create(option, UIAlertActionStyle.Default, _ => Save(id, option)));
        }
        else
        {
            alert.Message = "Enter a key name or mouse button. Clear the field to unassign.";
            alert.AddTextField(field =>
            {
                field.Text = profile.Get(id, fallback);
                field.AutocorrectionType = UITextAutocorrectionType.No;
                field.ClearButtonMode = UITextFieldViewMode.Always;
            });
            alert.AddAction(UIAlertAction.Create("Save", UIAlertActionStyle.Default, _ =>
            {
                var value = alert.TextFields![0].Text?.Trim() ?? "";
                if (value.Length > 0 && SdlInput.Parse(value) == 0)
                    NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(350), _ =>
                        Report("Unknown binding", "Enter a key such as Space or a button such as Mouse Left."));
                else
                    Save(id, value);
            }));
        }
        PresentViewController(alert, true, null);
    }

    private void Save(string id, string value)
    {
        try
        {
            profile.Save(id, value);
            TableView.ReloadData();
        }
        catch (IOException error)
        {
            NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(350), _ =>
                Report("Couldn’t save controls", error.Message));
        }
    }

    private void Report(string title, string message)
    {
        var alert = UIAlertController.Create(title, message, UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create("OK", UIAlertActionStyle.Cancel, null));
        PresentViewController(alert, true, null);
    }

    private (string Id, string Label, string Default) Describe(NSIndexPath path)
    {
        if (path.Section == 0)
        {
            var id = ModeIds[path.Row];
            return (id, ModeLabels[path.Row], id switch
            {
                "Pointer" => terraria ? "Aim only" : "Tap and drag",
                "Stick" => "In-game binding",
                "RenderScale" or "Renderer" or "TextureMemory" or "HDR" => "Automatic",
                "Performance" => "On",
                _ => "On"
            });
        }

        if (path.Section == 1)
            return InputProfile.TouchBindings[path.Row];

        var button = InputProfile.ControllerButtons[path.Row];
        return ($"Controller {button}", button, "");
    }
}
