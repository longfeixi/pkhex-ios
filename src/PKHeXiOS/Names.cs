using PKHeX.Core;

namespace PKHeXiOS;

/// <summary>Chinese (Simplified) name lookups from PKHeX.Core's embedded strings.</summary>
public static class Names
{
	private static readonly GameStrings Zh = Init();

	private static GameStrings Init()
	{
		LocalizeUtil.InitializeStrings("zh-Hans");
		return GameInfo.Strings;
	}

	public static string Species(ushort species) => Safe(Zh.specieslist, species, $"#{species}");
	public static string Move(ushort move) => move == 0 ? "（无）" : Safe(Zh.movelist, move, $"招式#{move}");
	public static string Ability(int ability) => Safe(Zh.abilitylist, ability, $"特性#{ability}");
	public static string NatureName(int nature) => Safe(Zh.natures, nature, $"性格#{nature}");
	public static IReadOnlyList<string> Natures => Zh.natures.Take(25).ToList();

	public static string VersionName(GameVersion version)
	{
		try { return GameInfo.GetVersionName(version); }
		catch { return version.ToString(); }
	}

	/// <summary>Resolve a move typed as Chinese name or numeric ID. Returns null if unknown.</summary>
	public static ushort? ParseMove(string text)
	{
		text = text.Trim();
		if (text.Length == 0 || text is "（无）" or "无" or "-")
			return 0;
		if (ushort.TryParse(text, out var id))
			return id < Zh.movelist.Length ? id : null;
		for (int i = 1; i < Zh.movelist.Length; i++)
		{
			if (string.Equals(Zh.movelist[i], text, StringComparison.Ordinal))
				return (ushort)i;
		}
		return null;
	}

	private static string Safe(IReadOnlyList<string> list, int index, string fallback)
		=> index >= 0 && index < list.Count && !string.IsNullOrEmpty(list[index]) ? list[index] : fallback;
}
