namespace PKHeXiOS;

public class App : Application
{
	public App()
	{
		ApplyAppearance();
	}

	public static void ApplyAppearance()
	{
		if (Current is null)
			return;
		Current.UserAppTheme = SaveSession.Appearance switch
		{
			1 => AppTheme.Light,
			2 => AppTheme.Dark,
			_ => AppTheme.Unspecified, // follow system
		};
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var nav = new NavigationPage(new MainPage());
		nav.Themed(NavigationPage.BarBackgroundColorProperty, Ui.Card);
		nav.Themed(NavigationPage.BarTextColorProperty, Ui.Text);
		return new Window(nav);
	}
}

// v0.3.11 retrigger build (runner capacity)
