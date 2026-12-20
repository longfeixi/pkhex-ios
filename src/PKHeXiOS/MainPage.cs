using Microsoft.Maui.ApplicationModel.DataTransfer;
using PKHeX.Core;

namespace PKHeXiOS;

public class MainPage : ContentPage
{
	private readonly Label _info = Ui.Label("尚未加载存档。点「导入存档」选择存档文件（例如 Switch 导出的 main）。", 15, color: Ui.SubText);
	private readonly Picker _location = Ui.Picker(new[] { "队伍" });
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly Button _exportButton = Ui.Button("导出存档");
	private bool _suppressLocationEvent;

	public MainPage()
	{
		Title = "PKHeX iOS";
		BackgroundColor = Ui.Bg;

		var importButton = Ui.Button("导入存档");
		importButton.Clicked += async (_, _) => await ImportAsync();

		_exportButton.IsEnabled = false;
		_exportButton.Clicked += async (_, _) => await ExportAsync();

		var buttons = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
			ColumnSpacing = 10,
		};
		buttons.Add(importButton, 0, 0);
		buttons.Add(_exportButton, 1, 0);

		_location.SelectedIndexChanged += (_, _) =>
		{
			if (!_suppressLocationEvent)
				RefreshList();
		};

		var layout = Ui.PageLayout();
		layout.Add(Ui.Label("宝可梦存档编辑器", 24, bold: true));
		layout.Add(buttons);
		layout.Add(Ui.CardFrame(_info));
		layout.Add(Ui.Label("位置", 14, color: Ui.SubText));
		layout.Add(_location);
		layout.Add(_list);
		layout.Add(Ui.Label("修改后请用「导出存档」保存，并自行备份原存档。导入时已自动在 App 内留一份原始备份。", 13, color: Ui.SubText));

		Content = new ScrollView { Content = layout };
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		// File handed over via share sheet / "Open in PKHeX iOS"
		if (SaveSession.IncomingFilePath is { } path)
		{
			SaveSession.IncomingFilePath = null;
			try
			{
				var data = await File.ReadAllBytesAsync(path);
				await LoadDataAsync(data, Path.GetFileName(path));
			}
			catch (Exception ex)
			{
				await DisplayAlert("导入失败", ex.Message, "好");
			}
			return;
		}

		RefreshList();
	}

	private async Task ImportAsync()
	{
		try
		{
			var result = await FilePicker.Default.PickAsync(new PickOptions
			{
				PickerTitle = "选择存档文件",
				FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
				{
					{ DevicePlatform.iOS, new[] { "public.data" } },
				}),
			});
			if (result is null)
				return;

			using var stream = await result.OpenReadAsync();
			using var ms = new MemoryStream();
			await stream.CopyToAsync(ms);
			await LoadDataAsync(ms.ToArray(), result.FileName);
		}
		catch (Exception ex)
		{
			await DisplayAlert("导入失败", ex.Message, "好");
		}
	}

	private async Task LoadDataAsync(byte[] data, string fileName)
	{
		var error = SaveSession.Load(data, fileName);
		if (error is not null)
		{
			await DisplayAlert("无法加载存档", error, "好");
			return;
		}

		var sav = SaveSession.Save!;
		_info.Text =
			$"训练家：{sav.OT}\n" +
			$"游戏：{Names.VersionName(sav.Version)}（第 {sav.Generation} 世代）\n" +
			$"游玩时间：{sav.PlayTimeString}\n" +
			$"文件：{SaveSession.FileName}" +
			(SaveSession.BackupPath is null ? "" : "\n原始备份：已保存在 App 内");
		_exportButton.IsEnabled = true;

		_suppressLocationEvent = true;
		var locations = new List<string> { "队伍" };
		for (int i = 0; i < sav.BoxCount; i++)
			locations.Add($"盒子 {i + 1}");
		_location.ItemsSource = locations;
		_location.SelectedIndex = 0;
		_suppressLocationEvent = false;

		RefreshList();
	}

	private void RefreshList()
	{
		_list.Children.Clear();
		var sav = SaveSession.Save;
		if (sav is null)
			return;

		int index = Math.Max(0, _location.SelectedIndex);
		if (index == 0)
		{
			if (!sav.HasParty || sav.PartyCount == 0)
			{
				_list.Add(Ui.Label("队伍里没有宝可梦。", 15, color: Ui.SubText));
				return;
			}
			for (int i = 0; i < sav.PartyCount; i++)
				AddRow(new SlotRef(true, 0, i));
		}
		else
		{
			int box = index - 1;
			bool any = false;
			for (int i = 0; i < sav.BoxSlotCount; i++)
			{
				var pk = SafeGet(new SlotRef(false, box, i));
				if (pk is null || pk.Species == 0)
					continue;
				any = true;
				AddRow(new SlotRef(false, box, i), pk);
			}
			if (!any)
				_list.Add(Ui.Label("这个盒子是空的。", 15, color: Ui.SubText));
		}
	}

	private static PKM? SafeGet(SlotRef slot)
	{
		try { return SaveSession.GetSlot(slot); }
		catch { return null; }
	}

	private void AddRow(SlotRef slot, PKM? known = null)
	{
		var pk = known ?? SafeGet(slot);
		if (pk is null || pk.Species == 0)
			return;

		var shiny = pk.IsShiny ? " ★闪光" : "";
		var egg = pk.IsEgg ? "（蛋）" : "";
		var title = $"{Names.Species(pk.Species)}{egg}  Lv.{pk.CurrentLevel}{shiny}";
		var sub = string.IsNullOrEmpty(pk.Nickname) || pk.Nickname == Names.Species(pk.Species)
			? slot.Describe()
			: $"昵称：{pk.Nickname} · {slot.Describe()}";

		var stack = new VerticalStackLayout { Spacing = 2 };
		stack.Add(Ui.Label(title, 17, bold: true));
		stack.Add(Ui.Label(sub, 13, color: Ui.SubText));

		var frame = Ui.CardFrame(stack);
		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) => await Navigation.PushAsync(new EditPage(slot));
		frame.GestureRecognizers.Add(tap);
		_list.Add(frame);
	}

	private async Task ExportAsync()
	{
		if (SaveSession.Save is null)
			return;
		try
		{
			var bytes = SaveSession.ExportBytes();
			var path = Path.Combine(FileSystem.CacheDirectory, SaveSession.FileName);
			await File.WriteAllBytesAsync(path, bytes);
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = "导出存档",
				File = new ShareFile(path),
			});
			SaveSession.Edited = false;
		}
		catch (Exception ex)
		{
			await DisplayAlert("导出失败", ex.Message, "好");
		}
	}
}
