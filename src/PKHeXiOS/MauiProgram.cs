using Microsoft.Extensions.Logging;
using Microsoft.Maui.Handlers;

namespace PKHeXiOS;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		DisableButtonChangeAnimations();
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}

	/// <summary>
	/// iOS cross-dissolves a UIButton's title (and tint/background)
	/// when it changes: switching bag pocket faded
	/// 一键添加「道具」 into 一键添加「树果」 with both texts
	/// ghosting over each other for ~0.25 s, and the box label
	/// 盒子 1/32 → 盒子 2/32 did the same. That fade — not layout
	/// rebuild — is the remaining switch flicker. Apply every
	/// button text/color change with animations disabled and strip
	/// any layer animation UIKit queued, so switches paint once.
	/// Covers all dynamic-text/color buttons: bag 一键添加/删除
	/// 「分类」, box label, category/dex chips, busy labels.
	/// </summary>
	private static void DisableButtonChangeAnimations()
	{
#if IOS
		static void NoAnimation(IButtonHandler handler, Microsoft.Maui.IButton view, Action<IButtonHandler, Microsoft.Maui.IButton> action)
		{
			UIKit.UIView.PerformWithoutAnimation(() => action(handler, view));
			if ((handler as ButtonHandler)?.PlatformView is UIKit.UIButton native)
			{
				// Same title for every control state: a stale
				// highlighted/selected title is what ghosted over
				// the new text during the cross-dissolve.
				UIKit.UIView.PerformWithoutAnimation(() =>
				{
					foreach (var state in new[]
					{
						UIKit.UIControlState.Normal,
						UIKit.UIControlState.Highlighted,
						UIKit.UIControlState.Selected,
						UIKit.UIControlState.Disabled,
					})
					{
						native.SetTitle((view as Microsoft.Maui.Controls.Button)?.Text, state);
						native.SetAttributedTitle(null, state);
					}
					if (native.Configuration is { } config)
					{
						var copy = (UIKit.UIButtonConfiguration)config.Copy();
						copy.Title = (view as Microsoft.Maui.Controls.Button)?.Text;
						copy.AttributedTitle = null;
						native.Configuration = copy;
					}
				});
				native.Layer.RemoveAllAnimations();
				native.TitleLabel?.Layer.RemoveAllAnimations();
				native.ImageView?.Layer.RemoveAllAnimations();
			}
		}

		ButtonHandler.Mapper.ModifyMapping(
			Microsoft.Maui.Controls.Button.TextProperty.PropertyName,
			(handler, view, action) => NoAnimation(handler, view, action));
		// Colors live on the view mapper chain: append a strip
		// pass after the normal mapping instead of replacing it.
		ButtonHandler.Mapper.AppendToMapping(
			Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty.PropertyName,
			(handler, view) => NoAnimation(handler, view, static (_, _) => { }));
		ButtonHandler.Mapper.AppendToMapping(
			Microsoft.Maui.Controls.Button.TextColorProperty.PropertyName,
			(handler, view) => NoAnimation(handler, view, static (_, _) => { }));
#endif
	}
}
