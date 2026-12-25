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
			return "无法识别这个存档文件。\n\n" +
				"请确认导入的是已解密的存档本体（例如 Switch 导出的 main 文件、" +
				"3DS 用 Checkpoint/JKSV 导出的存档），而不是加密的原始数据或压缩包。";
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
		// Cross-generation single files (e.g. a .pk7 imported while a
		// Z-A/SV save is loaded) must be converted to the save's entity
		// format first; SetBoxSlotAtIndex throws ArgumentException on a
		// format mismatch, which crashed the import flow.
		if (pk.GetType() != sav.PKMType)
		{
			var converted = EntityConverter.ConvertToType(pk, sav.PKMType, out var result);
			if (converted is null || converted.GetType() != sav.PKMType)
				throw new InvalidOperationException(
					$"这只宝可梦无法转换到当前存档的格式（{result}），不能写入。" +
					"请换一个包含该宝可梦的游戏版本存档再导入。");
			pk = converted;
		}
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


	// ---- Box .bin (desktop PKHeX boxdata/pcdata) ----

	public sealed record BoxBinaryInfo(int Boxes, int ChunkSize, bool IsCurrentFormat);

	private static readonly int[] KnownBoxChunkSizes =
		[408, 376, 360, 344, 328, 312, 260, 236, 232, 220, 196, 164, 136, 100, 84, 80];

	/// <summary>
	/// Detect desktop box binary: concatenated fixed-size box slots,
	/// 30 per box (boxdata = 1 box, pcdata = all boxes). Also detects
	/// other generations' chunk sizes so e.g. a Gen7 pcdata.bin
	/// (232*960=222720 bytes) can be converted into the current save.
	/// </summary>
	public static BoxBinaryInfo? DetectBoxBinary(byte[] data)
	{
		var sav = EnsureLoaded();
		if (!sav.HasBox || sav.BoxSlotCount != 30 || data.Length < 30 * 80)
			return null;
		int currentChunk = sav.SIZE_BOXSLOT;
		if (data.Length == currentChunk * 30)
			return new BoxBinaryInfo(1, currentChunk, true);
		if (data.Length == currentChunk * 30 * sav.BoxCount)
			return new BoxBinaryInfo(sav.BoxCount, currentChunk, true);

		BoxBinaryInfo? best = null;
		int bestScore = -1;
		foreach (int chunk in KnownBoxChunkSizes)
		{
			int boxBytes = chunk * 30;
			if (data.Length % boxBytes != 0)
				continue;
			int boxes = data.Length / boxBytes;
			if (boxes < 1 || boxes > 64)
				continue;
			int occupied = 0, valid = 0, invalid = 0;
			for (int i = 0; i < data.Length; i += chunk)
			{
				var slice = data.AsSpan(i, Math.Min(chunk, 344));
				if (slice.IndexOfAnyExcept((byte)0) < 0)
					continue;
				occupied++;
				try
				{
					var pk = EntityFormat.GetFromBytes(data.AsSpan(i, chunk).ToArray());
					if (pk is not null && pk.Species is >= 1 and <= 1025 && pk.ChecksumValid)
						valid++;
					else
						invalid++;
				}
				catch { invalid++; }
			}
			if (occupied == 0 || valid == 0 || valid < invalid)
				continue;
			int score = valid * 2 - invalid;
			if (score > bestScore)
			{
				bestScore = score;
				best = new BoxBinaryInfo(boxes, chunk, chunk == currentChunk);
			}
		}
		return best;
	}

	/// <summary>
	/// Import box .bin starting at <paramref name="startBox"/>.
	/// Returns (imported occupied count, skipped count).
	/// Same-format data uses desktop SetBoxBinary/SetPCBinary verbatim;
	/// other generations are parsed per slot and converted.
	/// </summary>
	public static (int Imported, int Skipped) ImportBoxBinary(byte[] data, BoxBinaryInfo info, int startBox)
	{
		var sav = EnsureLoaded();
		if (startBox < 0 || startBox + info.Boxes > sav.BoxCount)
			throw new InvalidOperationException(
				$"这个 .bin 有 {info.Boxes} 个盒子，当前存档只有 {sav.BoxCount} 个盒子，放不下。");

		if (info.IsCurrentFormat && info.Boxes == sav.BoxCount && startBox == 0)
		{
			if (!sav.SetPCBinary(data))
				throw new InvalidOperationException("盒子数据被锁定，无法导入。");
		}
		else if (info.IsCurrentFormat)
		{
			for (int b = 0; b < info.Boxes; b++)
			{
				var slice = data.AsSpan(b * info.ChunkSize * 30, info.ChunkSize * 30);
				if (!sav.SetBoxBinary(slice, startBox + b))
					throw new InvalidOperationException($"盒子 {startBox + b + 1} 被锁定，无法导入。");
			}
		}
		else
		{
			int skipped = 0;
			for (int i = 0; i < info.Boxes * 30; i++)
			{
				int box = startBox + i / 30, slot = i % 30;
				var chunk = data.AsSpan(i * info.ChunkSize, info.ChunkSize).ToArray();
				if (chunk.AsSpan().IndexOfAnyExcept((byte)0) < 0)
				{
					SetSlot(new SlotRef(false, box, slot), sav.BlankPKM);
					continue;
				}
				try
				{
					var pk = EntityFormat.GetFromBytes(chunk);
					if (pk is null || pk.Species == 0)
					{
						SetSlot(new SlotRef(false, box, slot), sav.BlankPKM);
						continue;
					}
					var converted = pk.GetType() == sav.PKMType
						? pk
						: EntityConverter.ConvertToType(pk, sav.PKMType, out _);
					if (converted is null || converted.GetType() != sav.PKMType)
					{
						skipped++;
						continue;
					}
					SetSlot(new SlotRef(false, box, slot), converted);
				}
				catch { skipped++; }
			}
			Edited = true;
			return (CountOccupied(startBox, info.Boxes), skipped);
		}
		Edited = true;
		return (CountOccupied(startBox, info.Boxes), 0);
	}

	private static int CountOccupied(int startBox, int boxes)
	{
		int count = 0;
		for (int b = startBox; b < startBox + boxes; b++)
			for (int slot = 0; slot < 30; slot++)
				if (SafeGetSlot(new SlotRef(false, b, slot)) is not null)
					count++;
		return count;
	}

	// ---- Export / single-PKM IO ----

	public static byte[] ExportBytes() => EnsureLoaded().Write().ToArray();

	/// <summary>
	/// Export file name: Switch saves (LGPE onward) are the single
	/// extensionless "main" file — never a .zip/archive and never the
	/// imported archive name. Older saves keep their original file
	/// name (a trailing .zip is stripped).
	/// </summary>
	public static string ExportFileName
	{
		get
		{
			var sav = EnsureLoaded();
			bool switchSave = sav.Generation >= 8
				|| sav.Version is GameVersion.GP or GameVersion.GE;
			if (switchSave)
				return "main";
			var name = Path.GetFileName(FileName ?? "");
			if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
				name = name[..^4];
			foreach (var c in Path.GetInvalidFileNameChars())
				name = name.Replace(c, '_');
			return string.IsNullOrWhiteSpace(name) ? "main" : name;
		}
	}

	public static byte[] ExportPkBytes(PKM pk)
	{
		var clone = pk.Clone();
		clone.ResetPartyStats();
		var bytes = new byte[clone.SIZE_PARTY];
		clone.WriteDecryptedDataParty(bytes);
		return bytes;
	}

	/// <summary>
	/// Parse a single .pk* file. Null if unrecognized. The file name
	/// extension disambiguates same-size formats (pk6/pk7/pb7,
	/// pk8/pb8, pk9/pa9), like desktop PKHeX.
	/// </summary>
	public static PKM? ImportPk(byte[] data, string? fileName = null)
	{
		try
		{
			string ext = Path.GetExtension(fileName ?? "").TrimStart('.');
			return FileUtil.TryGetPKM(data, out var pk, ext, EnsureLoaded()) ? pk : null;
		}
		catch { return null; }
	}
}
