using PKHeX.Core;

namespace PKHeXiOS;

/// <summary>Where a Pokémon lives in the loaded save.</summary>
public sealed record SlotRef(bool IsParty, int Box, int Slot)
{
	public string Describe() => IsParty ? $"队伍 {Slot + 1}" : $"盒子 {Box + 1} · 位置 {Slot + 1}";
}

/// <summary>Currently loaded save file plus import/export bookkeeping.</summary>
public static class SaveSession
{
	public static SaveFile? Save { get; private set; }
	public static string FileName { get; private set; } = "main";
	public static string? BackupPath { get; private set; }
	public static bool Edited { get; set; }

	/// <summary>Path of a file handed to us via the iOS share sheet / "Open in".</summary>
	public static string? IncomingFilePath { get; set; }

	/// <summary>
	/// Parse save bytes. Returns an error message (Chinese) or null on success.
	/// Keeps a backup copy of the original bytes in app storage.
	/// </summary>
	public static string? Load(byte[] data, string fileName)
	{
		SaveFile? sav;
		try
		{
			// Clone: SaveFile aliases the buffer and edits mutate it in place;
			// the caller's array must stay pristine for the backup copy.
			sav = SaveUtil.GetSaveFile((byte[])data.Clone(), fileName);
		}
		catch (Exception ex)
		{
			return $"存档解析失败：{ex.Message}";
		}

		if (sav is null)
		{
			return "无法识别这个存档文件。\n\n" +
				"请确认导入的是已解密的存档本体（例如 Switch 导出的 main 文件、" +
				"3DS 用 Checkpoint/JKSV 导出的存档），而不是加密的原始数据或压缩包。";
		}

		if (!sav.IsVersionValid())
			return "存档版本校验未通过，文件可能已损坏或不是完整的存档。";

		sav.Metadata.SetExtraInfo(fileName);
		Save = sav;
		FileName = string.IsNullOrWhiteSpace(fileName) ? "main" : fileName;
		Edited = false;

		try
		{
			var dir = Path.Combine(FileSystem.AppDataDirectory, "backups");
			Directory.CreateDirectory(dir);
			var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
			BackupPath = Path.Combine(dir, $"{stamp}-{FileName}");
			File.WriteAllBytes(BackupPath, data);
		}
		catch
		{
			BackupPath = null; // backup is best-effort, never block loading
		}

		return null;
	}

	public static PKM GetSlot(SlotRef slot)
	{
		var sav = Save ?? throw new InvalidOperationException("尚未加载存档");
		return slot.IsParty
			? sav.GetPartySlotAtIndex(slot.Slot)
			: sav.GetBoxSlotAtIndex(slot.Box, slot.Slot);
	}

	public static void SetSlot(SlotRef slot, PKM pk)
	{
		var sav = Save ?? throw new InvalidOperationException("尚未加载存档");
		if (slot.IsParty)
			sav.SetPartySlotAtIndex(pk, slot.Slot, EntityImportSettings.SlotTransition);
		else
			sav.SetBoxSlotAtIndex(pk, slot.Box, slot.Slot, EntityImportSettings.SlotTransition);
		Edited = true;
	}

	/// <summary>Serialize the (possibly edited) save back to bytes.</summary>
	public static byte[] ExportBytes()
	{
		var sav = Save ?? throw new InvalidOperationException("尚未加载存档");
		return sav.Write().ToArray();
	}
}
