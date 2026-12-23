using Microsoft.Maui.Storage;
using PKHeX.Core;

namespace PKHeXiOS;

/// <summary>Where a Pokémon lives in the loaded save.</summary>
public sealed record SlotRef(bool IsParty, int Box, int Slot)
{
	public string Describe() => IsParty ? $"队伍 {Slot + 1}" : $"盒子 {Box + 1} · 位置 {Slot + 1}";
}

/// <summary>
/// Currently loaded save (imported file or blank template) plus user settings
/// persisted in Preferences (template version, default OT/TID/SID, appearance).
/// </summary>
public static class SaveSession
{
	public static SaveFile? Save { get; private set; }
	public static string FileName { get; private set; } = "main";
	public static string? BackupPath { get; private set; }
	public static bool Edited { get; set; }
	/// <summary>True when the current save is a blank template (not imported).</summary>
	public static bool IsTemplate { get; private set; } = true;

	/// <summary>Path of a file handed to us via the iOS share sheet / "Open in".</summary>
	public static string? IncomingFilePath { get; set; }

	// ---- Persisted settings ----

	/// <summary>
	/// Blank-save version: first launch defaults to Z-A (first in the
	/// list), afterwards the last used version is remembered — set by
	/// switching template AND by importing a save of a known version.
	/// One-time migration: installs from before this change have a
	/// stored 究极之日/月 default they never chose, so reset once to
	/// Z-A; from then on the stored value is the user's own choice.
	/// </summary>
	public static GameVersion TemplateVersion
	{
		get
		{
			if (!Preferences.Default.Get("template_version_v2", false))
			{
				Preferences.Default.Set("template_version_v2", true);
				Preferences.Default.Set("template_version", (int)GameVersion.ZA);
				return GameVersion.ZA;
			}
			var stored = (GameVersion)Preferences.Default.Get("template_version", (int)GameVersion.ZA);
			// Validate persisted value: a bad/unsupported version must not
			// crash-loop the app on every relaunch.
			if (Names.TemplateVersions.All(v => v.Version != stored))
			{
				Preferences.Default.Set("template_version", (int)GameVersion.ZA);
				return GameVersion.ZA;
			}
			return stored;
		}
		set
		{
			Preferences.Default.Set("template_version_v2", true);
			Preferences.Default.Set("template_version", (int)value);
		}
	}

	public static string DefaultOT
	{
		get => Preferences.Default.Get("default_ot", "PKHeX");
		set => Preferences.Default.Set("default_ot", value);
	}

	public static uint DefaultTID
	{
		get => (uint)Preferences.Default.Get("default_tid", 12345);
		set => Preferences.Default.Set("default_tid", (int)value);
	}

	public static uint DefaultSID
	{
		get => (uint)Preferences.Default.Get("default_sid", 54321);
		set => Preferences.Default.Set("default_sid", (int)value);
	}

	/// <summary>0 = follow system, 1 = light, 2 = dark.</summary>
	public static int Appearance
	{
		get => Preferences.Default.Get("appearance", 0);
		set => Preferences.Default.Set("appearance", value);
	}

	// ---- Loading ----

	/// <summary>Ensure a save exists: blank template of the chosen version if none.</summary>
	public static SaveFile EnsureLoaded()
	{
		if (Save is not null)
			return Save;
		try
		{
			Save = CreateBlank(TemplateVersion);
		}
		catch
		{
			// Keep the remembered version; only this launch falls back.
			try { Save = CreateBlank(GameVersion.ZA); }
			catch { Save = CreateBlank(GameVersion.US); }
			IsTemplate = true;
		}
		return Save;
	}

	/// <summary>Switch to a fresh blank template of the given version.</summary>
	public static SaveFile LoadTemplate(GameVersion version)
	{
		// Create first, persist only on success so a failing version
		// can't poison the next launch.
		SaveFile blank;
		try
		{
			blank = CreateBlank(version);
			if (blank.BoxCount <= 0 || blank.BoxSlotCount <= 0)
				throw new InvalidOperationException("空白模板盒子数据异常");
		}
		catch
		{
			version = GameVersion.ZA;
			blank = CreateBlank(version);
		}
		TemplateVersion = version;
		Save = blank;
		FileName = "main";
		BackupPath = null;
		Edited = false;
		IsTemplate = true;
		return Save;
	}

	public static SaveFile CreateBlank(GameVersion version)
	{
		SaveFile sav;
		try
		{
			sav = BlankSaveFile.Get(version, DefaultOT, LanguageID.ChineseS);
		}
		catch
		{
			// Some versions (e.g. PLA in PKHeX.Core 26.12.2) don't map from
			// GameVersion; route through EntityContext instead.
			var context = version switch
			{
				GameVersion.PLA => EntityContext.Gen8a,
				GameVersion.BD or GameVersion.SP => EntityContext.Gen8b,
				GameVersion.ZA => EntityContext.Gen9a,
				GameVersion.GP or GameVersion.GE => EntityContext.Gen7b,
				_ => EntityContext.Gen7,
			};
			sav = BlankSaveFile.Get(context, DefaultOT, LanguageID.ChineseS);
			try { sav.Version = version; } catch { /* keep context version */ }
		}
		try { sav.SetDisplayID(DefaultTID, DefaultSID); } catch { /* older gens clamp */ }
		return sav;
	}

	/// <summary>
	/// Parse imported save bytes. Returns an error message (Chinese) or null.
	/// Keeps a backup copy of the original bytes in app storage.
	/// </summary>
	public static string? Load(byte[] data, string fileName)
	{
		SaveFile? sav;
		try
		{
			sav = SaveUtil.GetSaveFile((byte[])data.Clone(), fileName);
		}
		catch (Exception ex)
		{
			return $"存档解析失败：{ex.Message}";
		}

		if (sav is null)
		{
			var binNote = fileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
				? "\n\n这个 .bin 文件能被选中，但内容不是可识别的完整存档（例如图鉴数据文件就不是存档本体）；.bin 存档本体（如 GameCube 记忆存档）是可以导入的。"
				: "";
			return "无法识别这个存档文件。\n\n" +
				"请确认导入的是已解密的存档本体（例如 Switch 导出的 main 文件、" +
				"3DS 用 Checkpoint/JKSV 导出的存档），而不是加密的原始数据或压缩包。" + binNote;
		}

		if (!sav.IsVersionValid())
			return "存档版本校验未通过，文件可能已损坏或不是完整的存档。";

		sav.Metadata.SetExtraInfo(fileName);
		// Remember the imported version as the blank-save default too,
		// so the next launch opens on the version last used.
		if (Names.TemplateVersions.Any(v => v.Version == sav.Version))
			TemplateVersion = sav.Version;
		Save = sav;
		FileName = string.IsNullOrWhiteSpace(fileName) ? "main" : fileName;
		Edited = false;
		IsTemplate = false;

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
			BackupPath = null;
		}

		return null;
	}

	// ---- Slots ----

	public static PKM GetSlot(SlotRef slot)
	{
		var sav = EnsureLoaded();
		return slot.IsParty
			? sav.GetPartySlotAtIndex(slot.Slot)
			: sav.GetBoxSlotAtIndex(slot.Box, slot.Slot);
	}

	public static PKM? SafeGetSlot(SlotRef slot)
	{
		try
		{
			var pk = GetSlot(slot);
			return pk.Species == 0 ? null : pk;
		}
		catch { return null; }
	}

	public static void SetSlot(SlotRef slot, PKM pk)
	{
		var sav = EnsureLoaded();
		if (slot.IsParty)
			sav.SetPartySlotAtIndex(pk, slot.Slot, EntityImportSettings.SlotTransition);
		else
			sav.SetBoxSlotAtIndex(pk, slot.Box, slot.Slot, EntityImportSettings.SlotTransition);
		Edited = true;
	}

	public static void DeleteSlot(SlotRef slot)
	{
		var sav = EnsureLoaded();
		SetSlot(slot, sav.BlankPKM);
	}

	/// <summary>Swap two slots (either may be empty). Party gaps are compacted by PKHeX.</summary>
	public static void SwapSlots(SlotRef a, SlotRef b)
	{
		if (a == b)
			return;
		var sav = EnsureLoaded();
		var pa = GetSlot(a).Clone();
		var pb = GetSlot(b).Clone();
		// Write the non-party side first so party compaction can't shift indices.
		if (a.IsParty && !b.IsParty)
		{
			SetSlot(b, pa);
			SetSlot(a, pb.Species == 0 ? sav.BlankPKM : pb);
		}
		else
		{
			SetSlot(a, pb.Species == 0 && a.IsParty ? sav.BlankPKM : pb);
			SetSlot(b, pa);
		}
	}

	/// <summary>First empty box slot, scanning from the given box. Null if all full.</summary>
	public static SlotRef? FirstEmptyBoxSlot(int startBox = 0)
	{
		var sav = EnsureLoaded();
		for (int i = 0; i < sav.BoxCount; i++)
		{
			int box = (startBox + i) % sav.BoxCount;
			for (int slot = 0; slot < sav.BoxSlotCount; slot++)
			{
				if (SafeGetSlot(new SlotRef(false, box, slot)) is null)
					return new SlotRef(false, box, slot);
			}
		}
		return null;
	}

	// ---- Creating Pokémon ----

	/// <summary>Blank PKM for the current save with default trainer info applied.</summary>
	public static PKM CreateBlank(ushort species)
	{
		var sav = EnsureLoaded();
		var pk = sav.BlankPKM;
		pk.Species = species;
		pk.Form = 0;
		pk.Language = (int)LanguageID.ChineseS;
		ApplyDefaults(pk);
		try { pk.SetGender(pk.GetSaneGender()); } catch { }
		try { pk.RefreshAbility(0); } catch { }
		pk.CurrentLevel = 50;
		try
		{
			pk.SetNickname(SpeciesName.GetSpeciesNameGeneration(species, pk.Language, pk.Format));
		}
		catch { pk.Nickname = Names.Species(species); }
		pk.Version = sav.Version;
		pk.Ball = 4; // Poké Ball
		pk.ResetPartyStats();
		pk.RefreshChecksum();
		return pk;
	}

	/// <summary>Apply default OT/TID/SID from settings onto a PKM.</summary>
	public static void ApplyDefaults(PKM pk)
	{
		try
		{
			pk.OriginalTrainerName = DefaultOT;
			pk.OriginalTrainerGender = 0;
			pk.SetDisplayID(DefaultTID, DefaultSID);
		}
		catch { /* format may clamp; non-fatal */ }
	}

	// ---- Export / single-PKM IO ----

	public static byte[] ExportBytes() => EnsureLoaded().Write().ToArray();

	public static byte[] ExportPkBytes(PKM pk)
	{
		var clone = pk.Clone();
		clone.ResetPartyStats();
		var bytes = new byte[clone.SIZE_PARTY];
		clone.WriteDecryptedDataParty(bytes);
		return bytes;
	}

	/// <summary>Parse a single .pk* file. Null if unrecognized.</summary>
	public static PKM? ImportPk(byte[] data)
	{
		try { return EntityFormat.GetFromBytes(data); }
		catch { return null; }
	}
}
