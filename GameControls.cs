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
                surface = new TouchSurface(view.Bounds, bindings, profile.Get("Pointer", "Tap and drag"), Sync);
                view.AddSubview(surface);
            }
        }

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
        private static readonly string[] ActionIds = ["Use", "Interact", "Jump", "Inventory", "Heal", "Map"];
        private readonly IReadOnlyDictionary<string, int> bindings;
        private readonly string pointerMode;
        private readonly Action changed;
        private readonly Dictionary<IntPtr, Contact> contacts = [];
        private readonly UILabel pad;
        private readonly UILabel[] buttons;

        private sealed record Contact(string Target, CGPoint Position);

        public TouchSurface(CGRect frame, IReadOnlyDictionary<string, int> bindings, string pointerMode, Action changed)
            : base(frame)
        {
            this.bindings = bindings;
            this.pointerMode = pointerMode;
            this.changed = changed;
            BackgroundColor = UIColor.Clear;
            MultipleTouchEnabled = true;
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight;
            pad = Badge("↑\n←    →\n↓");
            buttons = ActionIds.Select(Badge).ToArray();
        }

        private UILabel Badge(string text)
        {
            var label = new UILabel
            {
                Text = text, TextAlignment = UITextAlignment.Center, Lines = 0,
                Font = UIFont.SystemFontOfSize(13, UIFontWeight.Semibold), TextColor = UIColor.White,
                BackgroundColor = UIColor.FromRGBA(0.07f, 0.09f, 0.13f, 0.57f),
                UserInteractionEnabled = false, IsAccessibilityElement = false
            };
            label.Layer.BorderColor = UIColor.White.ColorWithAlpha(0.38f).CGColor;
            label.Layer.BorderWidth = 1;
            label.ClipsToBounds = true;
            AddSubview(label);
            return label;
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            var inset = SafeAreaInsets;
            var size = (nfloat)Math.Clamp(Math.Min((double)Bounds.Width, (double)Bounds.Height) * 0.17, 46, 66);
            var padSize = size * 1.95f;
            var bottom = Bounds.Height - inset.Bottom - 12;
            var right = Bounds.Width - inset.Right - 12;
            pad.Frame = new CGRect(inset.Left + 12, bottom - padSize, padSize, padSize);
            pad.Layer.CornerRadius = padSize / 2;
            for (var i = 0; i < buttons.Length; i++)
            {
                var column = i % 2;
                var row = i / 2;
                buttons[i].Frame = new CGRect(right - (2 - column) * (size + 6) + 6,
                    bottom - (row + 1) * (size + 6) + 6, size, size);
                buttons[i].Layer.CornerRadius = size / 2;
                buttons[i].Hidden = bindings[ActionIds[i]] == 0;
            }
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
                var target = pad.Frame.Contains(point) ? "Move" : "Pointer";
                for (var i = 0; i < buttons.Length; i++)
                    if (!buttons[i].Hidden && buttons[i].Frame.Contains(point))
                    {
                        target = ActionIds[i];
                        break;
                    }

                if (target == "Pointer")
                {
                    if (contacts.Values.Any(contact => contact.Target == target))
                        continue;
                    if (pointerMode != "Trackpad")
                        Aim(point);
                }

                contacts[touch.Handle] = new Contact(target, point);
            }
            changed();
        }

        public override void TouchesMoved(NSSet touches, UIEvent? evt)
        {
            foreach (var touch in touches.ToArray<UITouch>())
            {
                if (!contacts.TryGetValue(touch.Handle, out var contact))
                    continue;
                var point = touch.LocationInView(this);
                if (contact.Target == "Pointer")
                {
                    if (pointerMode == "Trackpad" && Bounds.Width > 0 && Bounds.Height > 0)
                        SdlInput.MovePointer((float)((point.X - contact.Position.X) / Bounds.Width),
                            (float)((point.Y - contact.Position.Y) / Bounds.Height), true);
                    else
                        Aim(point);
                }
                contacts[touch.Handle] = contact with { Position = point };
            }
            changed();
        }

        public override void TouchesEnded(NSSet touches, UIEvent? evt) => EndTouches(touches);
        public override void TouchesCancelled(NSSet touches, UIEvent? evt) => EndTouches(touches);

        private void EndTouches(NSSet touches)
        {
            foreach (var touch in touches.ToArray<UITouch>())
                contacts.Remove(touch.Handle);
            changed();
        }

        public void ClearTouches() => contacts.Clear();

        private void Aim(CGPoint point)
        {
            if (Bounds.Width > 0 && Bounds.Height > 0)
                SdlInput.MovePointer((float)(point.X / Bounds.Width), (float)(point.Y / Bounds.Height), false);
        }

        public void CollectBindings(HashSet<int> result)
        {
            foreach (var contact in contacts.Values)
            {
                switch (contact.Target)
                {
                    case "Move":
                        var x = contact.Position.X - pad.Frame.GetMidX();
                        var y = contact.Position.Y - pad.Frame.GetMidY();
                        var deadzone = pad.Frame.Width * 0.14f;
                        if (Math.Abs((double)x) > deadzone)
                            result.Add(bindings[x < 0 ? "Left" : "Right"]);
                        if (Math.Abs((double)y) > deadzone)
                            result.Add(bindings[y < 0 ? "Up" : "Down"]);
                        break;
                    case "Pointer":
                        if (pointerMode == "Tap and drag")
                            result.Add(-1);
                        break;
                    default:
                        result.Add(bindings[contact.Target]);
                        break;
                }
            }
            result.Remove(0);
        }
    }
}
