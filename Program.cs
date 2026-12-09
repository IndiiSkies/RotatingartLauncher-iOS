using Foundation;
using UIKit;

namespace RotatingArtLauncher;

public static class Program
{
    public static void Main(string[] args)
    {
#if RAL_CORECLR_EXPERIMENT
        CoreClrRuntime.TestIfRequested(args);
#endif
        UIApplication.Main(args, null, typeof(AppDelegate));
    }
}

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    public override UISceneConfiguration GetConfiguration(
        UIApplication application, UISceneSession session, UISceneConnectionOptions options)
    {
        return new UISceneConfiguration("Launcher", session.Role)
        {
            DelegateClass = new ObjCRuntime.Class(typeof(LauncherSceneDelegate))
        };
    }
}

[Register("LauncherSceneDelegate")]
public sealed class LauncherSceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    [Export("window")]
    public UIWindow? Window { get; set; }

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions options)
    {
        if (scene is not UIWindowScene windowScene)
            return;

        Window = new UIWindow(windowScene)
        {
            RootViewController = new UINavigationController(new LibraryViewController())
        };
        Window.MakeKeyAndVisible();
    }
}
