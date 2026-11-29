using CoreGraphics;
using Foundation;
using GameController;
using ObjCRuntime;
using UIKit;

namespace RotatingArtLauncher;

internal sealed class GameControls : IDisposable
{
    private readonly NSTimer timer;
    private readonly NSObject backgroundObserver;
    private readonly InputProfile profile;
    private readonly Dictionary<string, int> bindings = new(StringComparer.Ordinal);
    private readonly Dictionary<int, uint> sent = [];
    private readonly HashSet<int> immediateRelease = [];
    private readonly HashSet<int> heldImmediately = [];
    private readonly HashSet<int> wanted = [];
    private readonly List<int> released = [];
    private readonly int[] controllerBindings;
    private readonly bool controllerAim;
    private TouchSurface? surface;
    private uint desktopInputSerial;
    private UIView? gameView;
    private UIButton? keyboardButton;
    private NSLayoutConstraint? keyboardLeading;
    private bool keyboardOpenedManually;
    private bool keyboardDismissed;
    private const int KeyboardButtonHeight = 44;
    private bool textInputActive;
    private long lastTextInputRequest;

    public Action? UpdateDisplay { get; set; }
    public Func<TouchScene>? ReadTouchScene { get; set; }
    public Func<bool>? ReadTextInput { get; set; }
    public Func<(double X, double Y)>? ReadAimOrigin { get; set; }
    public Action<int>? FaceAim { get; set; }
    public Action? TogglePauseMenu { get; set; }
    public Action<UIEdgeInsets, CGSize>? ApplyHudInsets { get; set; }
    private bool pauseRequested;

    public GameControls(InputProfile profile)
    {
        this.profile = profile;
        foreach (var (id, _, fallback) in InputProfile.TouchBindings)
            bindings[id] = SdlInput.Parse(profile.Get(id, fallback));
        controllerBindings = InputProfile.ControllerButtons
            .Select(name => SdlInput.Parse(profile.Get($"Controller {name}"))).ToArray();
        controllerAim = profile.Get("Stick") == "Mouse aim";
        backgroundObserver = NSNotificationCenter.DefaultCenter.AddObserver(
            UIApplication.WillResignActiveNotification, _ =>
            {
                Release();
                StopTextInput();
            });
        timer = NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromSeconds(1.0 / 60), _ => Update());
    }

    private void Update()
    {
        if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Active)
            return;

        var handle = SdlInput.GameWindow();
        if (handle == IntPtr.Zero)
            return;

        var window = Runtime.GetNSObject<UIWindow>(handle);
        var view = window?.RootViewController?.View;
        if (window is null || view is null)
            return;

        if (view != gameView)
        {
            Release();
            StopTextInput();
            RemoveSurface();
            RemoveKeyboardButton();
            gameView = view;
            if (profile.Get("Touch", "On") != "Off")
            {
                desktopInputSerial = SdlInput.DesktopInputSerial();
                SdlInput.ObserveDesktopInput(true);
                surface = new TouchSurface(view.Bounds, view, bindings,
                    profile.Get("Pointer", ReadTouchScene is null ? "Tap and drag" : "Aim only"),
                    ReadTouchScene is not null, ReadAimOrigin, Sync, RestoreTouchControls,
                    TogglePauseMenu is null ? null : () => pauseRequested = true);
                view.AddSubview(surface);
            }
            AddKeyboardButton(view);
        }

        UpdateDisplay?.Invoke();
        ApplyHudInsets?.Invoke(window.SafeAreaInsets, window.Bounds.Size);
        if (pauseRequested)
        {
            pauseRequested = false;
            TogglePauseMenu?.Invoke();
        }

        surface?.SetScene(ReadTouchScene?.Invoke() ?? TouchScene.Gameplay);
        var observed = SdlInput.DesktopInputSerial();
        if (surface is { } overlay && desktopInputSerial != observed)
        {
            desktopInputSerial = observed;
            if (!overlay.HasTouches)
                overlay.SetControlsVisible(false);
        }
        UpdateTextInput();
        if (keyboardLeading is { } leading)
        {
            // The left cutout can cover the icon once it rises above the keyboard.
            var visible = view.KeyboardLayoutGuide.LayoutFrame.Height > view.SafeAreaInsets.Bottom + 8;
            var inset = visible ? Math.Max(14, (double)view.SafeAreaInsets.Left + 8) : 14;
            if (leading.Constant != (nfloat)inset)
                leading.Constant = (nfloat)inset;
        }
        Sync();
    }

    private void AddKeyboardButton(UIView view)
    {
        var button = UIButton.FromType(UIButtonType.System);
        button.TranslatesAutoresizingMaskIntoConstraints = false;
        button.BackgroundColor = UIColor.FromRGBA(0.07f, 0.09f, 0.13f, 0.8f);
        button.Layer.CornerRadius = 12;
        button.TintColor = UIColor.White;
        button.IsAccessibilityElement = true;
        if (OperatingSystem.IsIOSVersionAtLeast(17))
            view.KeyboardLayoutGuide.UsesBottomSafeArea = false;
        button.TouchUpInside += ToggleKeyboard;
        view.AddSubview(button);
        keyboardLeading = button.LeadingAnchor.ConstraintEqualTo(view.LeadingAnchor, 14);
        NSLayoutConstraint.ActivateConstraints(
        [
            keyboardLeading,
            button.BottomAnchor.ConstraintEqualTo(view.KeyboardLayoutGuide.TopAnchor, -8),
            button.WidthAnchor.ConstraintEqualTo(KeyboardButtonHeight),
            button.HeightAnchor.ConstraintEqualTo(KeyboardButtonHeight)
        ]);
        keyboardButton = button;
        UpdateKeyboardButton();
    }

    private void RemoveKeyboardButton()
    {
        if (keyboardButton is not { } button)
            return;
        button.TouchUpInside -= ToggleKeyboard;
        button.RemoveFromSuperview();
        button.Dispose();
        keyboardButton = null;
        keyboardLeading = null;
    }

    private void ToggleKeyboard(object? sender, EventArgs e)
    {
        if (textInputActive)
        {
            StopTextInput();
            // Keep it hidden while the current in-game field still requests input.
            keyboardDismissed = true;
            lastTextInputRequest = Environment.TickCount64;
        }
        else
        {
            keyboardDismissed = false;
            keyboardOpenedManually = textInputActive = SdlInput.SetTextInput(true);
            UpdateKeyboardButton();
        }
    }

    private void UpdateKeyboardButton()
    {
        if (keyboardButton is not { } button)
            return;
        button.AccessibilityLabel = textInputActive ? "Hide Keyboard" : "Show Keyboard";
        button.SetImage(UIImage.GetSystemImage(textInputActive ? "keyboard.chevron.compact.down" : "keyboard"),
            UIControlState.Normal);
    }

    private void UpdateTextInput()
    {
        var now = Environment.TickCount64;
        if (ReadTextInput?.Invoke() == true)
        {
            lastTextInputRequest = now;
            if (!textInputActive && !keyboardDismissed)
            {
                textInputActive = SdlInput.SetTextInput(true);
                UpdateKeyboardButton();
            }
        }
        else if (now - lastTextInputRequest >= 250)
        {
            keyboardDismissed = false;
            // Terraria can briefly clear WritingText while a field is still active.
            if (textInputActive && !keyboardOpenedManually)
                StopTextInput();
        }
    }

    private void StopTextInput()
    {
        if (textInputActive)
            SdlInput.SetTextInput(false);
        textInputActive = false;
        keyboardOpenedManually = false;
        keyboardDismissed = false;
        UpdateKeyboardButton();
    }

    private void RemoveSurface()
    {
        if (surface is not null)
            SdlInput.ObserveDesktopInput(false);
        surface?.RemoveFromSuperview();
        surface?.Dispose();
        surface = null;
    }

    private void RestoreTouchControls()
    {
        desktopInputSerial = SdlInput.DesktopInputSerial();
        surface?.SetControlsVisible(true);
    }

    private void Sync()
    {
        if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Active)
            return;

        wanted.Clear();
        heldImmediately.Clear();
        var aimFacing = surface?.CollectBindings(wanted, heldImmediately) ?? 0;
        if (aimFacing != 0)
            FaceAim?.Invoke(aimFacing);
        if (controllerAim || controllerBindings.Any(binding => binding != 0))
        {
            foreach (var controller in GCController.Controllers)
            {
                if (controller.ExtendedGamepad is not { } pad)
                    continue;

                if (controllerAim)
                {
                    var x = pad.RightThumbstick.XAxis.Value;
                    var y = pad.RightThumbstick.YAxis.Value;
                    if (x * x + y * y > 0.04f)
                        SdlInput.MovePointer(x * 0.015f, -y * 0.015f, true);
                }

                ReadOnlySpan<GCControllerButtonInput?> buttons =
                [
                    pad.ButtonA, pad.ButtonB, pad.ButtonX, pad.ButtonY, pad.LeftShoulder,
                    pad.RightShoulder, pad.LeftTrigger, pad.RightTrigger, pad.DPad.Up,
                    pad.DPad.Down, pad.DPad.Left, pad.DPad.Right, pad.LeftThumbstickButton,
                    pad.RightThumbstickButton, pad.ButtonMenu
                ];
                for (var i = 0; i < controllerBindings.Length; i++)
                    if (controllerBindings[i] != 0 && buttons[i]?.IsPressed == true)
                        wanted.Add(controllerBindings[i]);
            }
        }

        // FNA polls SDL state. Give the game a frame to observe a short press.
        var frame = SdlInput.FrameSerial();
        released.Clear();
        foreach (var (binding, pressedFrame) in sent)
            if (!wanted.Contains(binding) && (frame != pressedFrame || immediateRelease.Contains(binding)))
                released.Add(binding);

        foreach (var binding in released)
        {
            SdlInput.Send(binding, false);
            sent.Remove(binding);
        }

        foreach (var binding in wanted)
            if (sent.TryAdd(binding, frame))
                SdlInput.Send(binding, true);

        immediateRelease.Clear();
        immediateRelease.UnionWith(heldImmediately);
    }

    private void Release()
    {
        surface?.ResetActiveTouches();
        surface?.ClearTouches();
        foreach (var binding in sent.Keys)
            SdlInput.Send(binding, false);
        sent.Clear();
        immediateRelease.Clear();
    }

    public void Dispose()
    {
        timer.Invalidate();
        timer.Dispose();
        NSNotificationCenter.DefaultCenter.RemoveObserver(backgroundObserver);
        backgroundObserver.Dispose();
        Release();
        StopTextInput();
        RemoveSurface();
        RemoveKeyboardButton();
    }

    private sealed class TouchSurface : UIView
    {
        private const string MoveStick = "Move stick";
        private const string AimStick = "Aim stick";
        private const string Pointer = "Pointer";
        private const string HudPointer = "HUD pointer";
        private const string AimMode = "Aim mode";
        private const string Pause = "Pause";
        private static readonly string[] ActionIds = ["Use", "Interact", "Jump", "Inventory", "Heal", "Map"];

        private readonly IReadOnlyDictionary<string, int> bindings;
        private readonly UIView renderView;
        private readonly string pointerMode;
        private readonly bool twinStick;
        private readonly Action changed;
        private readonly Action restoreTouchControls;
        private readonly Func<(double X, double Y)>? readAimOrigin;
        private readonly Dictionary<IntPtr, Contact> contacts = [];
        private readonly HashSet<IntPtr> activeTouches = [];
        public bool HasTouches => activeTouches.Count != 0;
        private readonly Stick movement;
        private readonly Stick aim;
        private readonly UILabel aimMode;
        private readonly UILabel pause;
        private readonly Action? requestPause;
        private readonly UILabel[] buttons;
        private TouchScene scene = TouchScene.Gameplay;
        private bool Gameplay => scene == TouchScene.Gameplay;
        private bool aimAndUse = true;
        private bool controlsVisible = true;

        private readonly record struct Contact(string Target, CGPoint Position, InventoryPress? Press = null);
        private bool pendingInventoryTap;
        private bool pendingInventoryRightTap;

        public TouchSurface(CGRect frame, UIView renderView, IReadOnlyDictionary<string, int> bindings, string pointerMode,
            bool twinStick, Func<(double X, double Y)>? readAimOrigin, Action changed,
            Action restoreTouchControls, Action? requestPause) : base(frame)
        {
            this.bindings = bindings;
            this.renderView = renderView;
            this.pointerMode = pointerMode;
            this.twinStick = twinStick;
            this.readAimOrigin = readAimOrigin;
            this.changed = changed;
            this.restoreTouchControls = restoreTouchControls;
            this.requestPause = requestPause;
            BackgroundColor = UIColor.Clear;
            MultipleTouchEnabled = true;
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight;
            movement = new Stick("Move");
            aim = new Stick("Aim");
            AddSubview(movement);
            AddSubview(aim);
            aimMode = AddBadge("Aim + use");
            pause = AddBadge("Pause");
            buttons = ActionIds.Select(AddBadge).ToArray();
            UpdateVisibility();
        }

        private UILabel AddBadge(string text)
        {
            var label = Badge(text);
            AddSubview(label);
            return label;
        }

        private static UILabel Badge(string text)
        {
            var label = new UILabel
            {
                Text = text, TextAlignment = UITextAlignment.Center,
                Font = UIFont.SystemFontOfSize(12, UIFontWeight.Semibold), TextColor = UIColor.White,
                AdjustsFontSizeToFitWidth = true, MinimumScaleFactor = 0.72f,
                BackgroundColor = UIColor.FromRGBA(0.07f, 0.09f, 0.13f, 0.62f),
                UserInteractionEnabled = false, IsAccessibilityElement = false
            };
            label.Layer.BorderColor = UIColor.White.ColorWithAlpha(0.4f).CGColor;
            label.Layer.BorderWidth = 1;
            label.ClipsToBounds = true;
            return label;
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            var inset = SafeAreaInsets;
            var size = (nfloat)Math.Clamp((double)Bounds.Height * 0.15, 52, 68);
            var stickSize = (nfloat)Math.Clamp((double)Bounds.Height * 0.33, 96, 144);
            var bottom = Bounds.Height - inset.Bottom - 20;
            var left = inset.Left + 20;
            var right = Bounds.Width - inset.Right - 20;
            var moveBottom = left < 58 ? bottom - KeyboardButtonHeight : bottom;
            movement.Frame = new CGRect(left, moveBottom - stickSize, stickSize, stickSize);
            aim.Frame = new CGRect(right - stickSize, bottom - stickSize, stickSize, stickSize);

            var actionBottom = twinStick ? bottom - stickSize - 8 : bottom;
            for (var index = 0; index < buttons.Length; index++)
            {
                var columns = twinStick ? 3 : 2;
                var column = index % columns;
                var row = index / columns;
                buttons[index].Frame = new CGRect(right - (columns - column) * (size + 6) + 6,
                    actionBottom - (row + 1) * (size + 6) + 6, size, size);
                buttons[index].Layer.CornerRadius = size / 2;
            }

            aimMode.Frame = new CGRect(left, moveBottom - stickSize - 56, 104, 46);
            aimMode.Layer.CornerRadius = 23;
            pause.Frame = new CGRect(left, inset.Top + 62, 64, 46);
            pause.Layer.CornerRadius = 23;
            UpdateSticks();
        }

        public void SetScene(TouchScene active)
        {
            if (scene == active)
                return;
            scene = active;
            ClearTouches();
            UpdateVisibility();
        }

        public void SetControlsVisible(bool visible)
        {
            if (controlsVisible == visible)
                return;
            controlsVisible = visible;
            if (!visible)
                ClearTouches();
            UpdateVisibility();
        }

        private void UpdateVisibility()
        {
            movement.Hidden = !controlsVisible || !Gameplay;
            aim.Hidden = movement.Hidden || !twinStick;
            aimMode.Hidden = aim.Hidden;
            pause.Hidden = !controlsVisible || requestPause is null ||
                scene is not (TouchScene.Gameplay or TouchScene.Inventory or TouchScene.Options);
            pause.Text = scene == TouchScene.Options ? "Back" : "Pause";
            for (var index = 0; index < buttons.Length; index++)
                buttons[index].Hidden = !controlsVisible || bindings[ActionIds[index]] == 0 ||
                    (!Gameplay && (scene != TouchScene.Inventory || ActionIds[index] != "Inventory"));
        }

        public override UIView? HitTest(CGPoint point, UIEvent? uievent)
        {
            if (uievent?.Type != UIEventType.Touches)
                return null;
            var touches = uievent.AllTouches?.ToArray<UITouch>();
            if (touches is { Length: > 0 } && touches.All(touch => !IsDirectTouch(touch)))
                return null;
            return PointInside(point, uievent) ? this : null;
        }

        private static bool IsDirectTouch(UITouch touch) =>
            touch.Type is UITouchType.Direct or UITouchType.Stylus;

        public override void TouchesBegan(NSSet touches, UIEvent? evt)
        {
            foreach (var touch in touches.ToArray<UITouch>())
            {
                if (!IsDirectTouch(touch))
                    continue;
                activeTouches.Add(touch.Handle);
                restoreTouchControls();
                var point = touch.LocationInView(this);
                var target = TargetAt(point);
                if (target is null || contacts.Values.Any(contact => contact.Target == target))
                    continue;
                var press = scene == TouchScene.Inventory && target == Pointer
                    ? new InventoryPress(Environment.TickCount64, (double)point.X, (double)point.Y) : null;
                contacts[touch.Handle] = new Contact(target, point, press);

                if (!HasAim() && (target == HudPointer ||
                    (target == Pointer && (!Gameplay || pointerMode != "Trackpad"))))
                    MovePointer(point);
            }
            UpdateSticks();
            changed();
        }

        private string? TargetAt(CGPoint point)
        {
            if (!movement.Hidden && movement.Contains(point))
                return MoveStick;
            if (!aim.Hidden && aim.Contains(point))
                return AimStick;
            if (!aimMode.Hidden && aimMode.Frame.Contains(point))
                return AimMode;
            if (!pause.Hidden && pause.Frame.Contains(point))
                return Pause;
            for (var index = 0; index < buttons.Length; index++)
                if (!buttons[index].Hidden && buttons[index].Frame.Contains(point))
                    return ActionIds[index];
            var location = renderView.ConvertPointFromView(point, this);
            var bounds = renderView.Bounds;
            if (!bounds.Contains(location))
                return null;
            // Keep the hotbar and top-row HUD tappable in Aim only mode.
            return twinStick && Gameplay && location.Y - bounds.Y < bounds.Height * 0.14
                ? HudPointer : Pointer;
        }

        public override void TouchesMoved(NSSet touches, UIEvent? evt)
        {
            foreach (var touch in touches.ToArray<UITouch>())
            {
                if (!contacts.TryGetValue(touch.Handle, out var contact))
                    continue;
                var point = touch.LocationInView(this);
                if (contact.Press is { } press)
                {
                    var frame = SdlInput.FrameSerial();
                    if (press.Move((double)point.X, (double)point.Y, frame))
                        MovePointer(new CGPoint(press.OriginX, press.OriginY));
                    else if (!press.Dragging || press.FollowDrag(frame))
                        MovePointer(point);
                }
                else if (contact.Target is Pointer or HudPointer)
                {
                    if (!HasAim())
                    {
                        var viewport = renderView.Frame.Size;
                        if (contact.Target == Pointer && Gameplay && pointerMode == "Trackpad" &&
                            viewport.Width > 0 && viewport.Height > 0)
                        {
                            SdlInput.MovePointer((float)((point.X - contact.Position.X) / viewport.Width),
                                (float)((point.Y - contact.Position.Y) / viewport.Height), true);
                        }
                        else
                            MovePointer(point);
                    }
                }
                contacts[touch.Handle] = contact with { Position = point };
            }
            UpdateSticks();
            changed();
        }

        public override void TouchesEnded(NSSet touches, UIEvent? evt) => EndTouches(touches, cancelled: false);
        public override void TouchesCancelled(NSSet touches, UIEvent? evt) => EndTouches(touches, cancelled: true);

        private void EndTouches(NSSet touches, bool cancelled)
        {
            foreach (var touch in touches.ToArray<UITouch>())
            {
                if (activeTouches.Remove(touch.Handle))
                    restoreTouchControls();
                if (!contacts.Remove(touch.Handle, out var contact) || cancelled)
                    continue;
                var point = touch.LocationInView(this);
                if (contact.Press is { } press)
                {
                    press.Update(Environment.TickCount64);
                    if (press.TapOnRelease || (press.RightClick && !press.RightClickObserved))
                    {
                        MovePointer(point);
                        pendingInventoryTap |= press.TapOnRelease;
                        pendingInventoryRightTap |= press.RightClick;
                    }
                }
                if (contact.Target == Pause && pause.Frame.Contains(point))
                    requestPause?.Invoke();
                if (contact.Target == AimMode && aimMode.Frame.Contains(point))
                {
                    aimAndUse = !aimAndUse;
                    aimMode.Text = aimAndUse ? "Aim + use" : "Aim only";
                }
            }
            UpdateSticks();
            changed();
        }

        public void ClearTouches()
        {
            pendingInventoryTap = false;
            pendingInventoryRightTap = false;
            contacts.Clear();
            UpdateSticks();
        }

        public void ResetActiveTouches() => activeTouches.Clear();

        private void UpdateSticks()
        {
            movement.SetDirection(Direction(MoveStick, movement));
            aim.SetDirection(Direction(AimStick, aim));
        }

        private CGPoint Direction(string target, Stick stick)
        {
            foreach (var contact in contacts.Values)
                if (contact.Target == target)
                    return stick.Direction(contact.Position);
            return CGPoint.Empty;
        }

        private bool HasAim() => ActiveDirection(Direction(AimStick, aim));

        private bool ActiveDirection(CGPoint vector) => vector.X * vector.X + vector.Y * vector.Y >= 0.18 * 0.18;

        private void MovePointer(CGPoint point)
        {
            var location = renderView.ConvertPointFromView(point, this);
            var bounds = renderView.Bounds;
            if (bounds.Width > 0 && bounds.Height > 0)
                SdlInput.MovePointer((float)((location.X - bounds.X) / bounds.Width),
                    (float)((location.Y - bounds.Y) / bounds.Height), false);
        }

        public int CollectBindings(HashSet<int> result, HashSet<int> held)
        {
            var aimVector = Direction(AimStick, aim);
            var aiming = ActiveDirection(aimVector);
            if (aiming)
            {
                var origin = readAimOrigin?.Invoke() ?? (X: 0.5, Y: 0.5);
                var bounds = renderView.Bounds;
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    // Keep the target within normal pickaxe and placement reach.
                    var distance = Math.Min((double)bounds.Width, (double)bounds.Height) * 0.115;
                    SdlInput.MovePointer((float)(origin.X + aimVector.X * distance / bounds.Width),
                        (float)(origin.Y + aimVector.Y * distance / bounds.Height), false);
                }
                if (aimAndUse)
                    result.Add(bindings["Use"]);
            }

            if (pendingInventoryTap)
            {
                result.Add(-1);
                pendingInventoryTap = false;
            }
            if (pendingInventoryRightTap)
            {
                result.Add(-3);
                pendingInventoryRightTap = false;
            }
            foreach (var contact in contacts.Values)
            {
                if (contact.Press is { } press)
                {
                    press.Update(Environment.TickCount64);
                    if (press.RightClick)
                    {
                        result.Add(-3); // Actual right mouse button, independent of Interact bindings.
                        press.RightClickObserved = true;
                    }
                    else if (press.Dragging)
                    {
                        if (press.FollowDrag(SdlInput.FrameSerial()))
                            MovePointer(new CGPoint(press.X, press.Y));
                        result.Add(-1);
                    }
                    continue;
                }
                switch (contact.Target)
                {
                    case MoveStick:
                        var movementVector = movement.Direction(contact.Position);
                        if (Math.Abs((double)movementVector.X) >= 0.25)
                            held.Add(bindings[movementVector.X < 0 ? "Left" : "Right"]);
                        if (Math.Abs((double)movementVector.Y) >= 0.36)
                            held.Add(bindings[movementVector.Y < 0 ? "Up" : "Down"]);
                        break;
                    case HudPointer:
                        if (!aiming)
                            result.Add(-1);
                        break;
                    case Pointer:
                        if (!Gameplay || (!aiming && pointerMode == "Tap and drag"))
                            result.Add(-1);
                        break;
                    case AimStick:
                    case AimMode:
                    case Pause:
                        break;
                    default:
                        result.Add(bindings[contact.Target]);
                        break;
                }
            }
            result.UnionWith(held);
            result.Remove(0);
            // Terraria can keep the original facing for the duration of a
            // swing even as the cursor crosses to the other side.
            return aiming && aimAndUse && Math.Abs((double)aimVector.X) >= 0.18
                ? Math.Sign((double)aimVector.X) : 0;
        }

        private sealed class Stick : UIView
        {
            private readonly UIView thumb;
            private readonly UILabel caption;
            private CGPoint direction;

            public Stick(string text)
            {
                UserInteractionEnabled = false;
                BackgroundColor = UIColor.FromRGBA(0.07f, 0.09f, 0.13f, 0.48f);
                Layer.BorderColor = UIColor.White.ColorWithAlpha(0.42f).CGColor;
                Layer.BorderWidth = 1;
                thumb = Badge("");
                thumb.BackgroundColor = UIColor.White.ColorWithAlpha(0.3f);
                AddSubview(thumb);
                caption = new UILabel
                {
                    Text = text, TextColor = UIColor.White, TextAlignment = UITextAlignment.Center,
                    Font = UIFont.SystemFontOfSize(11, UIFontWeight.Semibold), UserInteractionEnabled = false
                };
                AddSubview(caption);
            }

            public bool Contains(CGPoint point)
            {
                var x = point.X - Frame.GetMidX();
                var y = point.Y - Frame.GetMidY();
                return x * x + y * y <= Frame.Width * Frame.Width / 4;
            }

            public CGPoint Direction(CGPoint point)
            {
                var x = (double)(point.X - Frame.GetMidX());
                var y = (double)(point.Y - Frame.GetMidY());
                var reach = Math.Max(1, Math.Max((double)Frame.Width * 0.36, Math.Sqrt(x * x + y * y)));
                return new CGPoint(x / reach, y / reach);
            }

            public void SetDirection(CGPoint value)
            {
                if (direction == value)
                    return;
                direction = value;
                PositionThumb();
            }

            public override void LayoutSubviews()
            {
                base.LayoutSubviews();
                Layer.CornerRadius = Bounds.Width / 2;
                caption.Frame = new CGRect(0, Bounds.Height * 0.69, Bounds.Width, Bounds.Height * 0.25);
                PositionThumb();
            }

            private void PositionThumb()
            {
                var diameter = Bounds.Width * 0.37f;
                var travel = (Bounds.Width - diameter) * 0.46f;
                thumb.Frame = new CGRect(Bounds.GetMidX() - diameter / 2 + direction.X * travel,
                    Bounds.GetMidY() - diameter / 2 + direction.Y * travel, diameter, diameter);
                thumb.Layer.CornerRadius = diameter / 2;
            }
        }
    }
}
