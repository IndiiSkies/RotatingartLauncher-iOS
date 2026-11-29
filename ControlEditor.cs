using CoreGraphics;
using Foundation;
using UIKit;

namespace RotatingArtLauncher;

internal sealed record EditorControl(ControlPlacement Placement, CGSize Size, bool CanBind);

internal sealed class ControlEditor : UIView
{
    private readonly List<EditorControl> controls;
    private readonly Dictionary<string, UIView> badges = [];
    private readonly Func<UIViewController?> presenter;
    private readonly Func<string, int[]> parse;
    private readonly Func<List<ControlPlacement>, bool> save;
    private readonly UIView header = new();
    private readonly UILabel title = new();
    private readonly UILabel hint = new();
    private readonly UIButton close = UIButton.FromType(UIButtonType.System);
    private readonly UIButton restore = UIButton.FromType(UIButtonType.System);
    private readonly UILongPressGestureRecognizer addGesture;

    public ControlEditor(CGRect frame, IEnumerable<EditorControl> initial, Func<UIViewController?> presenter,
        Func<string, int[]> parse, Func<List<ControlPlacement>, bool> save) : base(frame)
    {
        this.presenter = presenter; this.parse = parse; this.save = save;
        controls = initial.Select(x => x with { Placement = x.Placement with { } }).ToList();
        AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight;
        BackgroundColor = UIColor.FromRGBA(.03f, .05f, .08f, .88f);
        AccessibilityLabel = "Custom controls editor";
        header.BackgroundColor = UIColor.FromRGBA(.06f, .09f, .14f, 1);
        AddSubview(header);
        title.Text = "Custom controls"; title.TextColor = UIColor.White;
        title.Font = UIFont.BoldSystemFontOfSize(19); header.AddSubview(title);
        hint.Text = "Hold an empty area to add · Drag to move · Tap to edit";
        hint.Font = UIFont.SystemFontOfSize(12); hint.TextColor = UIColor.LightGray;
        hint.AdjustsFontSizeToFitWidth = true; header.AddSubview(hint);
        close.SetImage(UIImage.GetSystemImage("xmark.circle.fill"), UIControlState.Normal);
        close.TintColor = UIColor.White; close.AccessibilityLabel = "Save and close controls editor";
        close.TouchUpInside += (_, _) => save(controls.Select(x => x.Placement with { }).ToList());
        header.AddSubview(close);
        restore.SetImage(UIImage.GetSystemImage("arrow.counterclockwise"), UIControlState.Normal);
        restore.TintColor = UIColor.White; restore.AccessibilityLabel = "Restore a removed control";
        restore.TouchUpInside += (_, _) => RestoreControl(); header.AddSubview(restore);
        addGesture = new UILongPressGestureRecognizer(g =>
        {
            if (g.State != UIGestureRecognizerState.Began) return;
            var point = g.LocationInView(this);
            if (point.Y < header.Frame.GetMaxY() || badges.Values.Any(b => b.Frame.Contains(point))) return;
            EditBinding(null, point);
        }) { MinimumPressDuration = .55, ShouldReceiveTouch = (_, touch) => touch.View == this };
        AddGestureRecognizer(addGesture);
        RebuildBadges();
    }

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        header.Frame = new CGRect(0, 0, Bounds.Width, SafeAreaInsets.Top + 76);
        title.Frame = new CGRect(SafeAreaInsets.Left + 16, SafeAreaInsets.Top + 8,
            Math.Max(100, (double)Bounds.Width - SafeAreaInsets.Left - SafeAreaInsets.Right - 122), 26);
        hint.Frame = new CGRect(SafeAreaInsets.Left + 16, SafeAreaInsets.Top + 40,
            Math.Max(100, (double)Bounds.Width - SafeAreaInsets.Left - SafeAreaInsets.Right - 32), 24);
        close.Frame = new CGRect(Bounds.Width - SafeAreaInsets.Right - 52, SafeAreaInsets.Top + 4, 44, 44);
        restore.Frame = new CGRect(close.Frame.X - 46, close.Frame.Y, 44, 44);
        foreach (var item in controls.Where(x => !x.Placement.Hidden)) Position(item);
        BringSubviewToFront(header);
    }

    private void Position(EditorControl item)
    {
        if (!badges.TryGetValue(item.Placement.Id, out var badge)) return;
        // Positions use the same safe-area coordinate system as the game overlay.
        var area = SafeAreaLayoutGuide.LayoutFrame;
        var center = CustomControls.Center(item.Placement, (double)area.X, (double)area.Y,
            (double)area.Width, (double)area.Height, (double)item.Size.Width, (double)item.Size.Height);
        // Keep editor handles clear of the fixed header. The saved coordinate
        // is unchanged unless the user actually drags this control.
        var y = Math.Max(center.Y - (double)item.Size.Height / 2, (double)header.Frame.GetMaxY() + 8);
        badge.Frame = new CGRect(center.X - item.Size.Width / 2, y, item.Size.Width, item.Size.Height);
    }

    private void RebuildBadges()
    {
        foreach (var badge in badges.Values) { badge.RemoveFromSuperview(); badge.Dispose(); }
        badges.Clear();
        foreach (var item in controls.Where(x => !x.Placement.Hidden))
        {
            var badge = new UIView { BackgroundColor = UIColor.FromRGBA(.15f, .38f, .66f, .9f) };
            badge.Layer.CornerRadius = (nfloat)(Math.Min((double)item.Size.Width, (double)item.Size.Height) / 2);
            badge.Layer.BorderWidth = 1.5f; badge.Layer.BorderColor = UIColor.FromRGB(.5f, .75f, 1).CGColor;
            var label = new UILabel(new CGRect(4, 18, item.Size.Width - 8, item.Size.Height - 22))
            {
                Text = item.Placement.Label, TextColor = UIColor.White, TextAlignment = UITextAlignment.Center,
                Font = UIFont.SystemFontOfSize(12, UIFontWeight.Semibold), AdjustsFontSizeToFitWidth = true,
                MinimumScaleFactor = .5f, UserInteractionEnabled = false, Lines = 2
            };
            badge.AddSubview(label);
            var remove = UIButton.FromType(UIButtonType.System);
            remove.Frame = new CGRect(item.Size.Width - 26, 0, 26, 26);
            remove.SetImage(UIImage.GetSystemImage("xmark.circle.fill"), UIControlState.Normal);
            remove.TintColor = UIColor.White; remove.AccessibilityLabel = $"Remove {item.Placement.Label}";
            remove.TouchUpInside += (_, _) => { item.Placement.Hidden = true; RebuildBadges(); };
            badge.AddSubview(remove);
            CGPoint origin = default;
            var pan = new UIPanGestureRecognizer(g =>
            {
                if (g.State == UIGestureRecognizerState.Began) origin = badge.Center;
                if (g.State is not (UIGestureRecognizerState.Began or UIGestureRecognizerState.Changed or UIGestureRecognizerState.Ended)) return;
                var delta = g.TranslationInView(this);
                var area = SafeAreaLayoutGuide.LayoutFrame;
                var normalized = CustomControls.Normalize((double)(origin.X + delta.X), (double)(origin.Y + delta.Y),
                    (double)area.X, (double)area.Y, (double)area.Width, (double)area.Height,
                    (double)item.Size.Width, (double)item.Size.Height);
                item.Placement.X = normalized.X; item.Placement.Y = normalized.Y; Position(item);
            });
            badge.AddGestureRecognizer(pan);
            if (item.CanBind)
            {
                var tap = new UITapGestureRecognizer(() => EditBinding(item, badge.Center));
                tap.RequireGestureRecognizerToFail(pan);
                badge.AddGestureRecognizer(tap);
            }
            badges[item.Placement.Id] = badge; AddSubview(badge);
        }
        SetNeedsLayout();
    }

    private void RestoreControl()
    {
        var hidden = controls.Where(x => x.Placement.Hidden).ToArray();
        var alert = UIAlertController.Create("Restore a control", hidden.Length == 0 ? "No removed controls." : null, UIAlertControllerStyle.ActionSheet);
        foreach (var item in hidden)
            alert.AddAction(UIAlertAction.Create(item.Placement.Label, UIAlertActionStyle.Default, _ =>
            { item.Placement.Hidden = false; RebuildBadges(); }));
        alert.AddAction(UIAlertAction.Create("Cancel", UIAlertActionStyle.Cancel, null));
        if (alert.PopoverPresentationController is { } popover)
        { popover.SourceView = restore; popover.SourceRect = restore.Bounds; }
        presenter()?.PresentViewController(alert, true, null);
    }

    private void EditBinding(EditorControl? item, CGPoint point)
    {
        var alert = UIAlertController.Create(item is null ? "Add control" : "Edit control",
            "Use any single key, such as R, or an optional hotkey such as Ctrl+R.", UIAlertControllerStyle.Alert);
        UITextField? keyField = null, labelField = null;
        alert.AddTextField(field =>
        {
            keyField = field; field.Placeholder = "Key (R) or hotkey (Ctrl+R)"; field.Text = item?.Placement.Binding;
            // Keep the standard letter/number keyboard; special keys are only an accessory.
            field.KeyboardType = UIKeyboardType.AsciiCapable;
            field.InputView = null;
            field.SpellCheckingType = UITextSpellCheckingType.No;
            field.AutocorrectionType = UITextAutocorrectionType.No;
            field.AutocapitalizationType = UITextAutocapitalizationType.None;
            field.InputAccessoryView = MakeHotkeyKeyboard(field);
            field.AccessibilityLabel = "Ather2D Hotkey";
        });
        alert.AddTextField(field => { labelField = field; field.Placeholder = "Button label (optional)"; field.Text = item?.Placement.Label; });
        var done = UIAlertAction.Create(item is null ? "Add" : "Apply", UIAlertActionStyle.Default, _ =>
        {
            var binding = keyField!.Text!.Trim().TrimEnd('+').Trim();
            var label = string.IsNullOrWhiteSpace(labelField!.Text) ? binding : labelField.Text.Trim();
            if (item is null)
            {
                var area = SafeAreaLayoutGuide.LayoutFrame;
                var normalized = CustomControls.Normalize((double)point.X, (double)point.Y, (double)area.X, (double)area.Y,
                    (double)area.Width, (double)area.Height, 56, 56);
                controls.Add(new EditorControl(new ControlPlacement { Id = "custom:" + Guid.NewGuid().ToString("N"),
                    Label = label, Binding = binding, X = normalized.X, Y = normalized.Y, Custom = true }, new CGSize(56, 56), true));
            }
            else { item.Placement.Binding = binding; item.Placement.Label = label; }
            RebuildBadges();
        });
        void Validate()
        {
            try { parse((keyField!.Text ?? "").Trim().TrimEnd('+').Trim()); done.Enabled = true; alert.Message = "A single letter or number works by itself. Modifiers are optional."; }
            catch (FormatException error) { done.Enabled = false; alert.Message = error.Message; }
        }
        keyField!.EditingChanged += (_, _) => Validate();
        // Accessory buttons edit Text programmatically, so also dispatch EditingChanged.
        alert.AddAction(UIAlertAction.Create("Cancel", UIAlertActionStyle.Cancel, null));
        alert.AddAction(done); Validate();
        presenter()?.PresentViewController(alert, true, null);
    }

    private static UIView MakeHotkeyKeyboard(UITextField field)
    {
        var accessory = new UIView(new CGRect(0, 0, 600, 70)) { BackgroundColor = UIColor.FromRGB(.09f, .12f, .17f),
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth };
        var label = new UILabel(new CGRect(12, 2, 500, 22)) { Text = "Ather2D Hotkey", TextColor = UIColor.White,
            Font = UIFont.BoldSystemFontOfSize(13), AutoresizingMask = UIViewAutoresizing.FlexibleWidth };
        accessory.AddSubview(label);
        string[][] rows = [["Ctrl", "Shift", "Alt", "Cmd", "Escape", "Tab", "Return", "Space", "Backspace", "Delete",
            "Left", "Up", "Down", "Right", "Home", "End", "PageUp", "PageDown", "Insert", "CapsLock", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Mouse Left", "Mouse Right", "Mouse Middle", "Plus"]];
        for (var row = 0; row < rows.Length; row++)
        {
            var scroll = new UIScrollView(new CGRect(0, 26 + row * 42, 600, 40)) { AutoresizingMask = UIViewAutoresizing.FlexibleWidth, ShowsHorizontalScrollIndicator = false };
            nfloat x = 8;
            foreach (var token in rows[row])
            {
                var key = UIButton.FromType(UIButtonType.System); var width = Math.Max(48, token.Length * 8 + 16);
                key.Frame = new CGRect(x, 1, width, 36); key.SetTitle(token, UIControlState.Normal);
                key.SetTitleColor(UIColor.White, UIControlState.Normal); key.BackgroundColor = UIColor.FromRGB(.22f, .27f, .34f);
                key.Layer.CornerRadius = 6;
                key.TouchUpInside += (_, _) =>
                {
                    var current = field.Text?.Trim() ?? "";
                    if (current.Length > 0 && !current.EndsWith('+')) current += "+";
                    field.Text = current + token + (token is "Ctrl" or "Shift" or "Alt" or "Cmd" ? "+" : "");
                    field.SendActionForControlEvents(UIControlEvent.EditingChanged);
                };
                scroll.AddSubview(key); x += width + 6;
            }
            scroll.ContentSize = new CGSize(x + 8, 40); accessory.AddSubview(scroll);
        }
        return accessory;
    }
}
