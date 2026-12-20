using Foundation;
using UIKit;

namespace PKHeXiOS;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

	/// <summary>
	/// Handles files opened via the share sheet / "Open in PKHeX iOS".
	/// Copies the file into the cache (the original is security-scoped)
	/// and lets MainPage pick it up on appearing.
	/// </summary>
	public override bool OpenUrl(UIApplication application, NSUrl url, NSDictionary options)
	{
		try
		{
			if (url.IsFileUrl)
			{
				bool scoped = url.StartAccessingSecurityScopedResource();
				try
				{
					var name = Path.GetFileName(url.Path ?? "main");
					if (string.IsNullOrWhiteSpace(name))
						name = "main";
					var dest = Path.Combine(FileSystem.CacheDirectory, "incoming-" + name);
					File.Copy(url.Path!, dest, overwrite: true);
					SaveSession.IncomingFilePath = dest;
				}
				finally
				{
					if (scoped)
						url.StopAccessingSecurityScopedResource();
				}
				return true;
			}
		}
		catch
		{
			// Fall through to default handling; user can still import manually.
		}
		return base.OpenUrl(application, url, options);
	}
}
