using Foundation;
using UIKit;
using WebKit;

namespace RotatingArtLauncher;

internal static class AppAnalytics
{
    private static WKWebView? measurement;
    private static readonly InformationNavigation navigation = new();
    internal static bool Enabled => NSUserDefaults.StandardUserDefaults.BoolForKey("Ather2DAnalytics");
    internal static void SetEnabled(bool enabled)
    {
        NSUserDefaults.StandardUserDefaults.SetBool(enabled, "Ather2DAnalytics");
        measurement?.StopLoading();
        measurement?.Dispose();
        measurement = null;
        if (enabled) Track("app_open");
    }
    internal static void Track(string name)
    {
        if (!Enabled || name is not ("app_open" or "game_launch")) return;
        measurement?.StopLoading();
        measurement?.Dispose();
        using var configuration = new WKWebViewConfiguration { WebsiteDataStore = WKWebsiteDataStore.NonPersistentDataStore };
        measurement = new WKWebView(CoreGraphics.CGRect.Empty, configuration);
        measurement.NavigationDelegate = navigation;
        measurement.LoadRequest(new NSUrlRequest(new NSUrl("https://ather2d.com/app-analytics#" + name)));
    }
}

internal sealed class InformationNavigation : WKNavigationDelegate
{
    public override void DecidePolicy(WKWebView webView, WKNavigationAction navigationAction, Action<WKNavigationActionPolicy> decisionHandler)
    {
        var url = navigationAction.Request.Url;
        decisionHandler(url?.Scheme == "https" && url.Host == "ather2d.com"
            ? WKNavigationActionPolicy.Allow : WKNavigationActionPolicy.Cancel);
    }
}

internal sealed class AboutViewController : UIViewController
{
    private static string LauncherName => NSBundle.MainBundle.InfoDictionary?["CFBundleDisplayName"]?.ToString() ?? "tModLoader Preview";
    private WKWebView? web;
    private UIBarButtonItem? analytics;
    private readonly InformationNavigation navigation = new();
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Title = "About " + LauncherName;
        View!.BackgroundColor = UIColor.SystemBackground;
        var description = new UILabel {
            Text = LauncherName + " runs your personally obtained tModLoader and Terraria files on iPhone using the FNA stack. Game files are installed separately by the desktop companion.",
            Lines = 0, Font = UIFont.PreferredSubheadline, TranslatesAutoresizingMaskIntoConstraints = false
        };
        using var config = new WKWebViewConfiguration { WebsiteDataStore = WKWebsiteDataStore.NonPersistentDataStore };
        web = new WKWebView(CoreGraphics.CGRect.Empty, config) { TranslatesAutoresizingMaskIntoConstraints = false, NavigationDelegate = navigation };
        View.AddSubview(description);
        View.AddSubview(web);
        NSLayoutConstraint.ActivateConstraints([
            description.TopAnchor.ConstraintEqualTo(View.SafeAreaLayoutGuide.TopAnchor, 12),
            description.LeadingAnchor.ConstraintEqualTo(View.LeadingAnchor, 20),
            description.TrailingAnchor.ConstraintEqualTo(View.TrailingAnchor, -20),
            web.TopAnchor.ConstraintEqualTo(description.BottomAnchor, 12),
            web.LeadingAnchor.ConstraintEqualTo(View.LeadingAnchor), web.TrailingAnchor.ConstraintEqualTo(View.TrailingAnchor),
            web.BottomAnchor.ConstraintEqualTo(View.BottomAnchor)
        ]);
        analytics = new UIBarButtonItem("Analytics: " + (AppAnalytics.Enabled ? "on" : "off"), UIBarButtonItemStyle.Plain, (_, _) => ToggleAnalytics());
        NavigationItem.RightBarButtonItem = analytics;
        web.LoadRequest(new NSUrlRequest(new NSUrl("https://ather2d.com/info")));
    }
    private void ToggleAnalytics()
    {
        if (AppAnalytics.Enabled) { Update(false); return; }
        var prompt = UIAlertController.Create("Share basic usage?", "Ather2D uses Google Analytics for app-open and game-launch events. Keys, accounts, game names, paths, files and saves are excluded. Google receives standard network information such as your IP address. This is optional.", UIAlertControllerStyle.Alert);
        prompt.AddAction(UIAlertAction.Create("Not now", UIAlertActionStyle.Cancel, null));
        prompt.AddAction(UIAlertAction.Create("Allow analytics", UIAlertActionStyle.Default, _ => Update(true)));
        PresentViewController(prompt, true, null);
    }
    private void Update(bool enabled)
    {
        AppAnalytics.SetEnabled(enabled);
        analytics!.Title = "Analytics: " + (enabled ? "on" : "off");
    }
}
