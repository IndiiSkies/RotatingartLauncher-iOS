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
    private readonly HashSet<int> wanted = [];
    private readonly List<int> released = [];
    private readonly int[] controllerBindings;
    private readonly bool controllerAim;
    private TouchSurface? surface;
    private IntPtr windowHandle;

    public Action? UpdateDisplay { get; set; }
    public Func<TouchScene>? ReadTouchScene { get; set; }
    public Func<(double X, double Y)>? ReadAimOrigin { get; set; }

    public GameControls(InputProfile profile)
    {
        this.profile = profile;
        foreach (var (id, _, fallback) in InputProfile.TouchBindings)
            bindings[id] = SdlInput.Parse(profile.Get(id, fallback));
        controllerBindings = InputProfile.ControllerButtons
            .Select(name => SdlInput.Parse(profile.Get($"Controller {name}"))).ToArray();
        controllerAim = profile.Get("Stick") == "Mouse aim";
        backgroundObserver = NSNotificationCenter.DefaultCenter.AddObserver(
            UIApplication.WillResignActiveNotification, _ => Release());
        timer = NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromSeconds(1.0 / 60), _ => Update());
    }

    private void Update()
    {
        if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Active)
            return;

        var handle = SdlInput.GameWindow();
        if (handle == IntPtr.Zero)
            return;

        UpdateDisplay?.Invoke();

        if (handle != windowHandle)
        {
            Release();
            surface?.RemoveFromSuperview();
            surface?.Dispose();
            surface = null;
            windowHandle = handle;
            if (profile.Get("Touch", "On") != "Off" &&
                Runtime.GetNSObject<UIWindow>(handle) is { RootViewController.View: { } view })
            {
                surface = new TouchSurface(view.Bounds, bindings,
                    profile.Get("Pointer", ReadTouchScene is null ? "Tap and drag" : "Aim only"),
                    ReadTouchScene is not null, ReadAimOrigin, Sync);
                view.AddSubview(surface);
            }
        }

        surface?.SetScene(ReadTouchScene?.Invoke() ?? TouchScene.Gameplay);
        Sync();
    }

    private void Sync()
    {
        if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Active)
            return;

        wanted.Clear();
        surface?.CollectBindings(wanted);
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
            if (!wanted.Contains(binding) && frame != pressedFrame)
                released.Add(binding);

        foreach (var binding in released)
        {
            SdlInput.Send(binding, false);
            sent.Remove(binding);
        }

        foreach (var binding in wanted)
            if (sent.TryAdd(binding, frame))
                SdlInput.Send(binding, true);
    }

    private void Release()
    {
        surface?.ClearTouches();
        foreach (var binding in sent.Keys)
            SdlInput.Send(binding, false);
        sent.Clear();
    }

    public void Dispose()
    {
        timer.Invalidate();
        timer.Dispose();
        NSNotificationCenter.DefaultCenter.RemoveObserver(backgroundObserver);
        backgroundObserver.Dispose();
        Release();
        surface?.RemoveFromSuperview();
        surface?.Dispose();
    }

    private sealed class TouchSurface : UIView
    {
        private const string MoveStick = "Move stick";
        private const string AimStick = "Aim stick";
        private const string Pointer = "Pointer";
        private const string HudPointer = "HUD pointer";
        private const string AimMode = "Aim mode";
        private static readonly string[] ActionIds = ["Use", "Interact", "Jump", "Inventory", "Heal", "Map"];

        private readonly IReadOnlyDictionary<string, int> bindings;
        private readonly string pointerMode;
        private readonly bool twinStick;
        private readonly Action changed;
        private readonly Func<(double X, double Y)>? readAimOrigin;
        private readonly Dictionary<IntPtr, Contact> contacts = [];
        private readonly Stick movement;
        private readonly Stick aim;
        private readonly UILabel aimMode;
        private readonly UILabel[] buttons;
        private TouchScene scene = TouchScene.Gameplay;
        private bool Gameplay => scene == TouchScene.Gameplay;
        private bool aimAndUse = true;

        private readonly record struct Contact(string Target, CGPoint Position);

        public TouchSurface(CGRect frame, IReadOnlyDictionary<string, int> bindings, string pointerMode,
            bool twinStick, Func<(double X, double Y)>? readAimOrigin, Action changed) : base(frame)
        {
            this.bindings = bindings;
            this.pointerMode = pointerMode;
            this.twinStick = twinStick;
            this.readAimOrigin = readAimOrigin;
            this.changed = changed;
            BackgroundColor = UIColor.Clear;
            MultipleTouchEnabled = true;
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight;
            movement = new Stick("Move");
            aim = new Stick("Aim");
            AddSubview(movement);
            AddSubview(aim);
            aimMode = AddBadge("Aim + use");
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
            var size = (nfloat)Math.Clamp((double)Bounds.Height * (twinStick ? 0.11 : 0.17), 36, 60);
            var stickSize = (nfloat)Math.Clamp((double)Bounds.Height * 0.29, 76, 130);
            var bottom = Bounds.Height - inset.Bottom - 12;
            var left = inset.Left + 12;
            var right = Bounds.Width - inset.Right - 12;
            movement.Frame = new CGRect(left, bottom - stickSize, stickSize, stickSize);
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

            aimMode.Frame = new CGRect(left, bottom - stickSize - 38, 80, 30);
            aimMode.Layer.CornerRadius = 15;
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

        private void UpdateVisibility()
        {
            movement.Hidden = !Gameplay;
            aim.Hidden = !Gameplay || !twinStick;
            aimMode.Hidden = aim.Hidden;
            for (var index = 0; index < buttons.Length; index++)
                buttons[index].Hidden = bindings[ActionIds[index]] == 0 ||
                    (!Gameplay && (scene != TouchScene.Inventory || ActionIds[index] != "Inventory"));
        }

        public override UIView? HitTest(CGPoint point, UIEvent? uievent)
        {
            if (uievent?.Type != UIEventType.Touches ||
                uievent.AllTouches?.ToArray<UITouch>().Any(touch => touch.Type == UITouchType.IndirectPointer) == true)
                return null;
            return PointInside(point, uievent) ? this : null;
        }

        public override void TouchesBegan(NSSet touches, UIEvent? evt)
        {
            foreach (var touch in touches.ToArray<UITouch>())
            {
                var point = touch.LocationInView(this);
                var target = TargetAt(point);
                if (contacts.Values.Any(contact => contact.Target == target))
                    continue;
                contacts[touch.Handle] = new Contact(target, point);

                if (!HasAim() && (target == HudPointer ||
                    (target == Pointer && (!Gameplay || pointerMode != "Trackpad"))))
                    MovePointer(point);
            }
            UpdateSticks();
            changed();
        }

        private string TargetAt(CGPoint point)
        {
            if (!movement.Hidden && movement.Contains(point))
                return MoveStick;
            if (!aim.Hidden && aim.Contains(point))
                return AimStick;
            if (!aimMode.Hidden && aimMode.Frame.Contains(point))
                return AimMode;
            for (var index = 0; index < buttons.Length; index++)
                if (!buttons[index].Hidden && buttons[index].Frame.Contains(point))
                    return ActionIds[index];
            // Keep the hotbar and top-row HUD tappable in Aim only mode.
            return twinStick && Gameplay && point.Y < SafeAreaInsets.Top + Bounds.Height * 0.12
                ? HudPointer : Pointer;
        }

        public override void TouchesMoved(NSSet touches, UIEvent? evt)
        {
            foreach (var touch in touches.ToArray<UITouch>())
            {
                if (!contacts.TryGetValue(touch.Handle, out var contact))
                    continue;
                var point = touch.LocationInView(this);
                if (contact.Target is Pointer or HudPointer)
                {
                    if (!HasAim() && contact.Target == Pointer && Gameplay && pointerMode == "Trackpad" && Bounds.Width > 0 && Bounds.Height > 0)
                    {
                        SdlInput.MovePointer((float)((point.X - contact.Position.X) / Bounds.Width),
                            (float)((point.Y - contact.Position.Y) / Bounds.Height), true);
                    }
                    else if (!HasAim())
                        MovePointer(point);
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
                if (contacts.Remove(touch.Handle, out var contact) && !cancelled &&
                    contact.Target == AimMode && aimMode.Frame.Contains(touch.LocationInView(this)))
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
            contacts.Clear();
            UpdateSticks();
        }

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
            if (Bounds.Width > 0 && Bounds.Height > 0)
                SdlInput.MovePointer((float)(point.X / Bounds.Width), (float)(point.Y / Bounds.Height), false);
        }

        public void CollectBindings(HashSet<int> result)
        {
            var aimVector = Direction(AimStick, aim);
            var aiming = ActiveDirection(aimVector);
            if (aiming)
            {
                var origin = readAimOrigin?.Invoke() ?? (X: 0.5, Y: 0.5);
                var distance = Math.Min((double)Bounds.Width, (double)Bounds.Height) * 0.44;
                MovePointer(new CGPoint(origin.X * Bounds.Width + aimVector.X * distance,
                    origin.Y * Bounds.Height + aimVector.Y * distance));
                if (aimAndUse)
                    result.Add(bindings["Use"]);
            }

            foreach (var contact in contacts.Values)
            {
                switch (contact.Target)
                {
                    case MoveStick:
                        var movementVector = movement.Direction(contact.Position);
                        if (Math.Abs((double)movementVector.X) >= 0.25)
                            result.Add(bindings[movementVector.X < 0 ? "Left" : "Right"]);
                        if (Math.Abs((double)movementVector.Y) >= 0.36)
                            result.Add(bindings[movementVector.Y < 0 ? "Up" : "Down"]);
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
                        break;
                    default:
                        result.Add(bindings[contact.Target]);
                        break;
                }
            }
            result.Remove(0);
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
