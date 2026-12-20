namespace PKHeXiOS;

public class App : Application
{
	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new NavigationPage(new MainPage())
		{
			BarBackgroundColor = Color.FromArgb("#121830"),
			BarTextColor = Colors.White,
		});
	}
}
