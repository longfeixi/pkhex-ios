using System.Globalization;
using System.Text;
using PKHeX.Core;

namespace PKHeXiOS;

/// <summary>Chinese name lookups + item-sprite slug mapping + version catalog.</summary>
public static class Names
{
	public static readonly GameStrings Zh = InitZh();
	public static readonly GameStrings En = GameInfo.GetStrings("en");

	private static GameStrings InitZh()
	{
		LocalizeUtil.InitializeStrings("zh-Hans");
		return GameInfo.Strings;
	}

	private static string Safe(IReadOnlyList<string> list, int index, string fallback)
		=> index >= 0 && index < list.Count && !string.IsNullOrEmpty(list[index]) ? list[index] : fallback;

	public static string Species(ushort species) => Safe(Zh.specieslist, species, $"#{species}");
	public static string Move(ushort move) => move == 0 ? "（无）" : Safe(Zh.movelist, move, $"招式#{move}");
	public static string Ability(int ability) => Safe(Zh.abilitylist, ability, $"特性#{ability}");
	public static string NatureName(int nature) => Safe(Zh.natures, nature, $"性格#{nature}");
	public static IReadOnlyList<string> Natures => Zh.natures.Take(25).ToList();
	public static string Item(int item) => item == 0 ? "（无）" : Safe(Zh.itemlist, item, $"道具#{item}");
	public static string Ball(int ball) => Safe(Zh.balllist, ball, $"球#{ball}");
	public static string TypeName(int type) => Safe(Zh.types, type, $"属性#{type}");
	public static string VersionName(GameVersion version)
	{
		try { return GameInfo.GetVersionName(version); }
		catch { return version.ToString(); }
	}

	public static string LocationName(PKM pk, bool egg)
	{
		var loc = egg ? pk.EggLocation : pk.MetLocation;
		try
		{
			var name = Zh.GetLocationName(egg, loc, pk.Format, pk.Generation, pk.Version);
			return string.IsNullOrEmpty(name) ? $"地点#{loc}" : name;
		}
		catch { return $"地点#{loc}"; }
	}

	/// <summary>All met-location (id, name) pairs for a generation/version, for pickers.</summary>
	public static List<(int Id, string Name)> Locations(byte generation, GameVersion version)
	{
		var result = new List<(int, string)>();
		try
		{
			var set = Zh.GetLocations(generation, version);
			if (set is null)
				return result;
			foreach (var (bank, names) in set.GetAll())
			{
				var span = names.Span;
				for (int i = 0; i < span.Length; i++)
				{
					if (!string.IsNullOrWhiteSpace(span[i]))
						result.Add((bank * 10000 + i, span[i]));
				}
			}
		}
		catch { /* picker falls back to numeric entry */ }
		return result;
	}

	public static string FormName(ushort species, byte form, EntityContext context)
	{
		if (form == 0)
			return "普通";
		try
		{
			var name = FormConverter.GetStringFromForm(species, form, Zh, context);
			return string.IsNullOrEmpty(name) ? $"形态{form}" : name;
		}
		catch { return $"形态{form}"; }
	}

	// ---- Item sprite slugs (PokeAPI sprites: sprites/items/{slug}.png) ----
	// Slugified English item name + exceptions. Verified against the PokeAPI
	// sprite listing: balls/berries/medicine/common items all resolve.

	private static readonly Dictionary<string, string> SlugExceptions = new()
	{
		["upgrade"] = "up-grade",
		["leek"] = "stick",
		["health-feather"] = "hp-up",
		["muscle-feather"] = "protein",
		["resist-feather"] = "iron",
		["genius-feather"] = "calcium",
		["clever-feather"] = "zinc",
		["swift-feather"] = "carbos",
		["pretty-feather"] = "pretty-wing",
		["bike"] = "mach-bike",
	};

	public static string? ItemSlug(int itemId)
	{
		if (itemId <= 0 || itemId >= En.itemlist.Length)
			return null;
		var name = En.itemlist[itemId];
		if (string.IsNullOrWhiteSpace(name) || name is "???" or "---")
			return null;
		int cut = name.IndexOfAny(['(', '[']);
		if (cut > 0)
			name = name[..cut].Trim();
		var slug = Slugify(name);
		if (slug.Length == 0)
			return null;
		if (SlugExceptions.TryGetValue(slug, out var mapped))
			return mapped;
		// Z-Crystals are stored as "{name}-z--held" in PokeAPI sprites.
		if (slug.EndsWith("-z", StringComparison.Ordinal))
			return slug + "--held";
		// TMs/HMs have per-type icons we can't derive from the name alone.
		if (slug.Length > 2 && (slug.StartsWith("tm", StringComparison.Ordinal) || slug.StartsWith("hm", StringComparison.Ordinal)) && char.IsDigit(slug[2]))
			return "tm-normal";
		return slug;
	}

	// Ball value -> item ID (mirrors GameStrings.Items_Ball in PKHeX.Core).
	private static readonly ushort[] BallItemIds =
	[
		0000, 0001, 0002, 0003, 0004, 0005, 0006, 0007, 0008, 0009,
		0010, 0011, 0012, 0013, 0014, 0015, 0016, 0492, 0493, 0494,
		0495, 0496, 0497, 0498, 0499, 0576, 0851,
		1785, 1710, 1711,
		1712, 1713, 1746, 1747, 1748, 1749, 1750, 1771,
	];

	public static string? BallSlug(int ball)
		=> ball >= 0 && ball < BallItemIds.Length ? ItemSlug(BallItemIds[ball]) : null;

	public static string Slugify(string name)
	{
		var norm = name.Normalize(NormalizationForm.FormD);
		var sb = new StringBuilder();
		foreach (var ch in norm)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
				continue;
			if (ch is '\'' or '.' or '’')
				continue;
			if (char.IsLetterOrDigit(ch))
				sb.Append(char.ToLowerInvariant(ch));
			else if (sb.Length > 0 && sb[^1] != '-')
				sb.Append('-');
		}
		return sb.ToString().Trim('-');
	}

	// ---- Blank-save template versions (settings) ----

	public static readonly (string Label, GameVersion Version)[] TemplateVersions =
	[
		("传说 宝可梦 Z-A", GameVersion.ZA),
		("朱", GameVersion.SL),
		("紫", GameVersion.VL),
		("传说 阿尔宙斯", GameVersion.PLA),
		("晶灿钻石", GameVersion.BD),
		("明亮珍珠", GameVersion.SP),
		("剑", GameVersion.SW),
		("盾", GameVersion.SH),
		("去吧！皮卡丘", GameVersion.GP),
		("去吧！伊布", GameVersion.GE),
		("究极之日", GameVersion.US),
		("究极之月", GameVersion.UM),
		("太阳", GameVersion.SN),
		("月亮", GameVersion.MN),
		("欧米伽红宝石", GameVersion.OR),
		("阿尔法蓝宝石", GameVersion.AS),
		("X", GameVersion.X),
		("Y", GameVersion.Y),
		("黑 2", GameVersion.B2),
		("白 2", GameVersion.W2),
		("黑", GameVersion.B),
		("白", GameVersion.W),
		("心金", GameVersion.HG),
		("魂银", GameVersion.SS),
		("白金", GameVersion.Pt),
		("钻石", GameVersion.D),
		("珍珠", GameVersion.P),
		("绿宝石", GameVersion.E),
		("火红", GameVersion.FR),
		("叶绿", GameVersion.LG),
		("红宝石", GameVersion.R),
		("蓝宝石", GameVersion.S),
		("水晶", GameVersion.C),
		("金", GameVersion.GD),
		("银", GameVersion.SI),
		("黄", GameVersion.YW),
		("红", GameVersion.RD),
		("绿", GameVersion.GN),
		("蓝", GameVersion.BU),
	];

	public static int GenerationOfSpecies(ushort species) => species switch
	{
		<= 151 => 1,
		<= 251 => 2,
		<= 386 => 3,
		<= 493 => 4,
		<= 649 => 5,
		<= 721 => 6,
		<= 809 => 7,
		<= 905 => 8,
		_ => 9,
	};

	/// <summary>Detailed legality issue lines in Chinese (empty = fully legal).</summary>
	public static List<string> LegalityIssues(PKM pk, SaveFile? sav, bool isParty)
	{
		var lines = new List<string>();
		try
		{
			var origin = isParty ? StorageSlotType.Party : StorageSlotType.Box;
			var la = sav is null
				? new LegalityAnalysis(pk, origin)
				: new LegalityAnalysis(pk, sav.Personal, origin);
			if (la.Valid)
				return lines;
			var ctx = LegalityLocalizationContext.Create(la, "zh-Hans");
			foreach (var result in la.Results)
			{
				if (result.Valid)
					continue;
				try { lines.Add(ctx.Humanize(result)); }
				catch { lines.Add(result.Result.ToString()); }
			}
			if (lines.Count == 0)
				lines.Add("合法性未通过（无详细原因）");
		}
		catch (Exception ex)
		{
			lines.Add($"合法性检查失败：{ex.Message}");
		}
		return lines;
	}
}
