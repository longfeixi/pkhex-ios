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

	// TM/HM/TR display names (v0.3.19): the bag/picker used to show only
	// the machine number (招式学习器０１), so users could not tell which
	// move a TM teaches. The move depends on the save's game, not the
	// item id alone (TM001 is 头锤 in Z-A, 百万吨重拳 in SV/SwSh), so the
	// mapping is built per save: the TM pouch's legal item list is in
	// machine order, and PKHeX.Core's MachineMoves tables give the move
	// taught at each position. Cached per (save type, version).
	private static readonly Dictionary<string, (Dictionary<int, string> Names, Dictionary<int, ushort> Moves)> TmNameCache = new();

	public static string ItemDisplayName(SaveFile? sav, int item)
	{
		if (sav is null || item <= 0)
			return Item(item);
		var map = TmNames(sav).Names;
		return map.TryGetValue(item, out var name) ? name : Item(item);
	}

	/// <summary>Move a TM/HM/TR item teaches in this save's game, or 0
	/// if the item is not a machine. Used by the held-item picker to
	/// list only machines whose move the current Pokémon can learn.</summary>
	public static ushort TmMove(SaveFile? sav, int item)
		=> sav is not null && item > 0 && TmNames(sav).Moves.TryGetValue(item, out var move) ? move : (ushort)0;

	private static (Dictionary<int, string> Names, Dictionary<int, ushort> Moves) TmNames(SaveFile sav)
	{
		string key = $"{sav.GetType().Name}|{sav.Version}";
		lock (TmNameCache)
		{
			if (TmNameCache.TryGetValue(key, out var cached))
				return cached;
		}
		var map = new Dictionary<int, string>();
		var moveMap = new Dictionary<int, ushort>();
		try
		{
			var moves = MachineMovesFor(sav);
			if (moves.Length > 0 && sav.Context is EntityContext.Gen1)
			{
				// Gen1 has no TM pouch list; map by item id ranges.
				for (int id = 201; id <= 250; id++)
				{
					moveMap[id] = moves[id - 201];
					map[id] = $"{Move(moves[id - 201])} · 招式学习器{id - 200:00}";
				}
				for (int id = 196; id <= 200; id++)
				{
					moveMap[id] = moves[50 + id - 196];
					map[id] = $"{Move(moves[50 + id - 196])} · 秘传学习器{id - 195:00}";
				}
			}
			else if (moves.Length > 0)
			{
				var legal = sav.Inventory.Info.GetItems(InventoryType.TMHMs);
				for (int i = 0; i < legal.Length; i++)
				{
					int id = legal[i];
					if (id <= 0 || map.ContainsKey(id))
						continue;
					var (move, label) = MachineEntry(sav, moves, i, id);
					if (move != 0)
					{
						moveMap[id] = move;
						map[id] = $"{Move(move)} · {label}";
					}
				}
			}
		}
		catch { /* no TM pouch (PLA) or blank template: plain names */ }
		lock (TmNameCache)
			TmNameCache[key] = (map, moveMap);
		return (map, moveMap);
	}

	// (move, label) for the i-th legal TM/HM/TR item. Z-A/SV/SwSh do
	// not zip: Z-A display numbers are remapped, SV/SwSh MachineMoves
	// include an unreleased TM00 (百万吨重拳, item 1230) that shifts
	// the table. Verified against PKHeX.Core tables 2026-12-25.
	private static (ushort Move, string Label) MachineEntry(
		SaveFile sav, ushort[] moves, int index, int itemId)
	{
		switch (sav.Context)
		{
			case EntityContext.Gen9a:
			{
				int oldSeq = itemId switch
				{
					>= 328 and <= 419 => itemId - 327,
					>= 618 and <= 620 => itemId - 525,
					>= 690 and <= 693 => itemId - 594,
					>= 2160 => itemId - 2060,
					_ => 0,
				};
				if (oldSeq <= 0)
					return ((ushort)0, "");
				int display = ItemConverter.GetTechnicalMachineIndex9a((ushort)oldSeq);
				return display >= 1 && display <= moves.Length
					? (moves[display - 1], $"招式学习器{display:000}")
					: ((ushort)0, "");
			}
			case EntityContext.Gen9:
			{
				// Order: TM001-099, TM00 (item 1230), TM100-229.
				int display = itemId == 1230 ? 0
					: index < 99 ? index + 1 : index;
				return display < moves.Length
					? (moves[display], $"招式学习器{display:000}")
					: ((ushort)0, "");
			}
			case EntityContext.Gen8:
			{
				// Order: TM01-99, TR00-99, TM00 (item 1230) last.
				// moves = Technical[0..99] + Record[0..99].
				if (itemId == 1230)
					return (moves[0], "招式学习器00");
				if (index < 99)
					return (moves[index + 1], $"招式学习器{index + 1:00}");
				int tr = index - 99;
				return tr < 100
					? (moves[100 + tr], $"招式记录{tr:00}")
					: ((ushort)0, "");
			}
			default:
			{
				if (index >= moves.Length)
					return ((ushort)0, "");
				int tmCount = sav.Context switch
				{
					EntityContext.Gen4 => 92,
					EntityContext.Gen5 => 95,
					EntityContext.Gen3 or EntityContext.Gen2 => 50,
					_ => int.MaxValue,
				};
				string label = index < tmCount
					? $"招式学习器{index + 1:00}"
					: $"秘传学习器{index - tmCount + 1:00}";
				return (moves[index], label);
			}
		}
	}

	private static ushort[] MachineMovesFor(SaveFile sav)
	{
		static ushort[] Cat(ReadOnlySpan<ushort> a, ReadOnlySpan<ushort> b)
		{
			var r = new ushort[a.Length + b.Length];
			a.CopyTo(r);
			b.CopyTo(r.AsSpan(a.Length));
			return r;
		}
		static ushort[] FromBytes(ReadOnlySpan<byte> a)
		{
			var r = new ushort[a.Length];
			for (int i = 0; i < a.Length; i++)
				r[i] = a[i];
			return r;
		}
		return sav.Context switch
		{
			EntityContext.Gen9a => PersonalInfo9ZA.MachineMoves.ToArray(),
			EntityContext.Gen9 => PersonalInfo9SV.MachineMoves.ToArray(),
			EntityContext.Gen8 => Cat(PersonalInfo8SWSH.MachineMovesTechnical, PersonalInfo8SWSH.MachineMovesRecord),
			EntityContext.Gen8b => PersonalInfo8BDSP.MachineMoves.ToArray(),
			EntityContext.Gen7b => LearnSource7GG.MachineMoves.ToArray(),
			EntityContext.Gen7 => PersonalInfo7.MachineMoves.ToArray(),
			EntityContext.Gen6 => (sav.Version is GameVersion.OR or GameVersion.AS
				? LearnSource6AO.MachineMoves : LearnSource6XY.MachineMoves).ToArray(),
			EntityContext.Gen5 => PersonalInfo5BW.MachineMoves.ToArray(),
			EntityContext.Gen4 => Cat(PersonalInfo4.MachineMovesTechnical,
				sav.Version is GameVersion.HG or GameVersion.SS
					? PersonalInfo4.MachineMovesHiddenHGSS : PersonalInfo4.MachineMovesHiddenDPPt),
			EntityContext.Gen3 => Cat(PersonalInfo3.MachineMovesTechnical, PersonalInfo3.MachineMovesHidden),
			EntityContext.Gen2 => FromBytes(PersonalInfo2.MachineMoves),
			_ => [],
		};
	}
	public static string Ball(int ball) => Safe(Zh.balllist, ball, $"球#{ball}");
	public static string TypeName(int type) => Safe(Zh.types, type, $"属性#{type}");
	public static string VersionName(GameVersion version)
	{
		try { return GameInfo.GetVersionName(version); }
		catch { return version.ToString(); }
	}

	// ---- Pure logic shared by the MAUI UI and SmokeTest ----

	/// <summary>
	/// Square shiny (方闪) vs star shiny (星闪): PKHeX.Core defines
	/// Shiny.AlwaysSquare as ShinyXor == 0 and AlwaysStar as ShinyXor == 1
	/// (ShinyExtensions.IsValid). Any other shiny XOR (2..15) displays as
	/// star, matching the games that differentiate the two.
	/// </summary>
	public static bool IsSquareShiny(PKM pk) => pk.IsShiny && pk.ShinyXor == 0;

	/// <summary>
	/// Alpha （头目） encounter: only Legends: Arceus (Gen8a) and
	/// Legends: Z-A (Gen9a) have alpha Pokémon. Other generations'
	/// encounters are never alpha, whatever flags they carry.
	/// </summary>
	public static bool IsAlphaEncounter(IEncounterTemplate enc)
		=> enc.Context is EntityContext.Gen8a or EntityContext.Gen9a
			&& enc is IAlphaReadOnly { IsAlpha: true };

	/// <summary>
	/// Make a generated Pokémon alpha when its encounter is alpha:
	/// native IsAlpha on PA8/PA9, plus the 头目之证 mark on formats
	/// that carry it (e.g. an alpha encounter generated into SV,
	/// where the mark is how alpha origin is represented).
	/// </summary>
	public static bool ApplyEncounterAlpha(PKM pk, IEncounterTemplate enc)
	{
		if (!IsAlphaEncounter(enc))
			return false;
		if (pk is IAlpha alpha)
			alpha.IsAlpha = true;
		if (pk is IRibbonSetMark9 mark9)
			mark9.RibbonMarkAlpha = true;
		ApplyAlphaScalars(pk);
		return true;
	}

	/// <summary>Top-right corner badge kinds (box/party/detail sprites).</summary>
	public enum CornerBadgeKind { None, Alpha, Dynamax, Tera }

	/// <summary>
	/// Corner badge follows the CURRENT game (the opened save), not
	/// the Pokémon's origin: an alpha from Arceus/Z-A shows the alpha
	/// icon there, but the tera-type gem once it is in Scarlet/Violet,
	/// and the dynamax icon in Sword/Shield.
	/// </summary>
	public static CornerBadgeKind CornerBadge(EntityContext currentContext, PKM pk)
	{
		switch (currentContext)
		{
			case EntityContext.Gen8a:
			case EntityContext.Gen9a:
				return pk is IAlphaReadOnly { IsAlpha: true }
					|| pk is IRibbonSetMark9 { RibbonMarkAlpha: true }
					? CornerBadgeKind.Alpha
					: CornerBadgeKind.None;
			case EntityContext.Gen8:
				return pk is IGigantamaxReadOnly { CanGigantamax: true }
					|| pk is IDynamaxLevel { DynamaxLevel: > 0 }
					? CornerBadgeKind.Dynamax
					: CornerBadgeKind.None;
			case EntityContext.Gen9:
				return CornerBadgeKind.Tera;
			default:
				return CornerBadgeKind.None;
		}
	}

	/// <summary>Fill fraction (0..1) for a value bar; 31/31 IV must be 1.</summary>
	public static double BarFillRatio(int value, int min, int max)
		=> max <= min ? 0 : Math.Clamp((double)(value - min) / (max - min), 0, 1);

	/// <summary>
	/// Highest EV one stat may be dragged to without the total passing
	/// <paramref name="totalMax"/> (510). If the current total is already
	/// over the cap (legacy/illegal data), the stat may not increase past
	/// its current value but can still be dragged down.
	/// </summary>
	public static int EvCapForStat(IReadOnlyList<int> evs, int index, int perStatMax = 252, int totalMax = 510)
	{
		int others = 0;
		for (int i = 0; i < evs.Count; i++)
		{
			if (i != index)
				others += evs[i];
		}
		int remaining = Math.Clamp(totalMax - others, 0, perStatMax);
		int current = index >= 0 && index < evs.Count ? evs[index] : 0;
		return Math.Max(Math.Min(current, perStatMax), remaining);
	}

	// Internal nature-modification order (GetNatureModification): ATK/DEF/SPE/SPA/SPD.
	private static readonly string[] NatureStatNames = ["攻击", "防御", "速度", "特攻", "特防"];

	/// <summary>性格增减标签，如「+攻击 −特攻」；中性性格为「无增减」。</summary>
	public static string NatureEffectLabel(int nature)
	{
		if (nature < 0 || nature >= 25)
			return "无增减";
		var n = (Nature)nature;
		var (up, dn) = n.GetNatureModification();
		if (n.IsNeutralOrInvalid(up, dn))
			return "无增减";
		return $"+{NatureStatNames[up]} −{NatureStatNames[dn]}";
	}

	/// <summary>
	/// Database 闪光 filter. 闪光 = the encounter CAN be shiny
	/// (Random / Always / AlwaysStar / AlwaysSquare); only Never is
	/// excluded. 非闪光 = not forced shiny (Random allowed, Always*
	/// excluded). Counting only Shiny.Always made can-be-shiny
	/// encounters (e.g. Dialga in Brilliant Diamond) unfindable.
	/// </summary>
	public static bool ShinyFilterPasses(Shiny encounterShiny, bool shinyOnly)
		=> shinyOnly
			? encounterShiny != Shiny.Never
			: encounterShiny is Shiny.Random or Shiny.Never;

	/// <summary>Short shiny label for a database card: 必闪光 / 可闪光 / "".</summary>
	public static string ShinyLabel(Shiny encounterShiny) => encounterShiny switch
	{
		Shiny.Always or Shiny.AlwaysStar or Shiny.AlwaysSquare => "★ 必闪光",
		Shiny.Random => "☆ 可闪光",
		_ => "",
	};

	/// <summary>
	/// Which marks （证章） this Pokémon can legally carry, per
	/// PKHeX.Core MarkRules against its matched encounter. Encounter
	/// marks (Mark8 set) are individually legal or not, but only ONE
	/// of them may be present at a time (MarkVerifier).
	/// </summary>
	public static HashSet<RibbonIndex> LegalMarks(PKM pk)
	{
		var legal = new HashSet<RibbonIndex>();
		try
		{
			var la = new LegalityAnalysis(pk);
			var enc = la.EncounterMatch;
			var evos = la.Info.EvoChainsAllGens;
			if (MarkRules.IsEncounterMarkAllowed(enc, pk))
			{
				for (var mark = RibbonIndex.MarkLunchtime; mark <= RibbonIndex.MarkSlump; mark++)
				{
					if (MarkRules.IsEncounterMarkValid(mark, pk, enc))
						legal.Add(mark);
				}
			}
			if (MarkRules.IsMarkAllowedJumbo(evos, pk))
				legal.Add(RibbonIndex.MarkJumbo);
			if (MarkRules.IsMarkAllowedMini(evos, pk))
				legal.Add(RibbonIndex.MarkMini);
			if (MarkRules.IsMarkValidItemFinder(evos))
				legal.Add(RibbonIndex.MarkItemfinder);
			if (MarkRules.IsMarkValidPartner(evos))
				legal.Add(RibbonIndex.MarkPartner);
			if (MarkRules.IsMarkValidGourmand(evos))
				legal.Add(RibbonIndex.MarkGourmand);
			if (enc is IAlphaReadOnly { IsAlpha: true })
				legal.Add(RibbonIndex.MarkAlpha);
			if (MarkRules.IsMarkPresentMightiest(enc)
				|| (enc.Species == (int)global::PKHeX.Core.Species.Mew && evos.HasVisitedGen9))
				legal.Add(RibbonIndex.MarkMightiest);
			if (MarkRules.IsMarkPresentTitan(enc))
				legal.Add(RibbonIndex.MarkTitan);
		}
		catch { /* unknown encounter: no mark can be vouched legal */ }
		return legal;
	}

	/// <summary>
	/// 一键合法证章： set every legal Gen9 mark, clear illegal marks,
	/// and keep exactly one legal encounter mark (the current one if
	/// legal, otherwise the first legal one) since more than one
	/// encounter mark is itself illegal. Returns marks now set.
	/// </summary>
	public static int ApplyLegalMarks(PKM pk)
	{
		if (pk is not IRibbonIndex ribbons)
			return 0;
		var legal = LegalMarks(pk);
		int set = 0;
		// Gen9 marks: legal on, illegal off.
		foreach (var mark in new[]
		{
			RibbonIndex.MarkJumbo, RibbonIndex.MarkMini, RibbonIndex.MarkItemfinder,
			RibbonIndex.MarkPartner, RibbonIndex.MarkGourmand, RibbonIndex.MarkAlpha,
			RibbonIndex.MarkMightiest, RibbonIndex.MarkTitan,
		})
		{
			bool on = legal.Contains(mark);
			ribbons.SetRibbon((int)mark, on);
			if (on)
				set++;
		}
		// Encounter marks: keep one legal, clear the rest.
		RibbonIndex? keep = null;
		for (var mark = RibbonIndex.MarkLunchtime; mark <= RibbonIndex.MarkSlump; mark++)
		{
			if (keep is null && legal.Contains(mark) && ribbons.GetRibbon((int)mark))
				keep = mark;
		}
		keep ??= legal
			.Where(m => m is >= RibbonIndex.MarkLunchtime and <= RibbonIndex.MarkSlump)
			.OrderBy(m => (int)m)
			.Select(m => (RibbonIndex?)m)
			.FirstOrDefault();
		for (var mark = RibbonIndex.MarkLunchtime; mark <= RibbonIndex.MarkSlump; mark++)
		{
			bool on = mark == keep;
			ribbons.SetRibbon((int)mark, on);
			if (on)
				set++;
		}
		return set;
	}

	/// <summary>Alpha Pokémon are max size: height/weight/scale all 255.</summary>
	public static void ApplyAlphaScalars(PKM pk)
	{
		if (pk is IScaledSize scaled)
		{
			scaled.HeightScalar = 255;
			scaled.WeightScalar = 255;
		}
		if (pk is IScaledSize3 scale3)
			scale3.Scale = 255;
	}

	public static bool IsEncounterMark(RibbonIndex mark)
		=> mark is >= RibbonIndex.MarkLunchtime and <= RibbonIndex.MarkSlump;

	/// <summary>
	/// Why selecting <paramref name="adding"/> conflicts with the marks
	/// already selected / obtainable, or null when fine. Encounter marks
	/// （相遇证章 incl. 命运之证）: only ONE may exist. 巨大/微小之证 are
	/// mutually exclusive. A mark outside the legal set is unobtainable
	/// for this Pokémon (warning only, selection still allowed).
	/// </summary>
	public static string? MarkConflictWarning(
		RibbonIndex adding, IReadOnlyCollection<RibbonIndex> selected,
		IReadOnlyCollection<RibbonIndex> legal, bool blockOnly)
	{
		if (IsEncounterMark(adding)
			&& selected.Any(m => m != adding && IsEncounterMark(m)))
			return "相遇证章只能获得一个，已有其他相遇证章，不能同时选择。";
		if (adding == RibbonIndex.MarkJumbo && selected.Contains(RibbonIndex.MarkMini))
			return "巨大之证与微小之证不兼容，不能同时选择。";
		if (adding == RibbonIndex.MarkMini && selected.Contains(RibbonIndex.MarkJumbo))
			return "微小之证与巨大之证不兼容，不能同时选择。";
		if (!blockOnly && !legal.Contains(adding))
			return "这个证章对当前宝可梦不可合法获得，选上会不合法。";
		return null;
	}

	/// <summary>
	/// Z-A 加强招式： set every legally-obtainable plus-move flag
	/// (natural + TM, seed-of-mastery level bypass like PKHeX's own
	/// CommonEdits) so current moves pass the plus-flag legality check.
	/// Returns flags now set, 0 for non-ZA formats.
	/// </summary>
	public static int ApplyLegalPlusFlags(PKM pk)
	{
		if (pk is not IPlusRecord plus || pk.PersonalInfo is not IPermitPlus permit)
			return 0;
		try
		{
			plus.SetPlusFlags(pk, permit, PlusRecordApplicatorOption.LegalSeedTM);
		}
		catch { return 0; }
		int count = 0;
		for (int i = 0; i < permit.PlusCountUsed; i++)
			if (plus.GetMovePlusFlag(i))
				count++;
		return count;
	}

	/// <summary>Plus flag for one move (Z-A moves page toggle).</summary>
	public static bool GetPlusFlag(PKM pk, ushort move)
	{
		if (move == 0 || pk is not IPlusRecord plus || pk.PersonalInfo is not IPermitPlus permit)
			return false;
		int index = permit.PlusMoveIndexes.IndexOf(move);
		return index >= 0 && plus.GetMovePlusFlag(index);
	}

	public static bool SetPlusFlag(PKM pk, ushort move, bool value)
	{
		if (move == 0 || pk is not IPlusRecord plus || pk.PersonalInfo is not IPermitPlus permit)
			return false;
		int index = permit.PlusMoveIndexes.IndexOf(move);
		if (index < 0)
			return false;
		plus.SetMovePlusFlag(index, value);
		return true;
	}

	/// <summary>One row of a move-record self-select list （加强/回忆）.</summary>
	public sealed record MoveRecordEntry(int Index, ushort Move, bool Legal,
		Func<bool> Get, Action<bool> Set);

	/// <summary>
	/// 加强招式记录器 rows (Z-A): every plus-record slot with its move,
	/// whether it is legally obtainable for this Pokémon (same rule as
	/// 一键加强招式， computed by snapshot/apply/restore so nothing is
	/// mutated), and get/set for the flag.
	/// </summary>
	public static List<MoveRecordEntry> PlusRecordEntries(PKM pk)
	{
		var entries = new List<MoveRecordEntry>();
		if (pk is not IPlusRecord plus || pk.PersonalInfo is not IPermitPlus permit)
			return entries;
		int count = permit.PlusCountUsed;
		var saved = new bool[count];
		for (int i = 0; i < count; i++)
			saved[i] = plus.GetMovePlusFlag(i);
		ApplyLegalPlusFlags(pk);
		var legal = new bool[count];
		for (int i = 0; i < count; i++)
			legal[i] = plus.GetMovePlusFlag(i);
		for (int i = 0; i < count; i++)
			plus.SetMovePlusFlag(i, saved[i]);
		var indexes = permit.PlusMoveIndexes;
		for (int i = 0; i < count; i++)
		{
			int index = i;
			entries.Add(new MoveRecordEntry(index, indexes[index], legal[index],
				() => plus.GetMovePlusFlag(index),
				v => plus.SetMovePlusFlag(index, v)));
		}
		return entries;
	}

	/// <summary>
	/// 回忆招式自选 rows (non-ZA): TR record flags （剑盾/朱紫） or
	/// move-shop purchased+mastered flags （阿尔宙斯）. Legal = the
	/// species is permitted to learn it. Empty when the format has no
	/// relearn record system.
	/// </summary>
	public static List<MoveRecordEntry> RelearnRecordEntries(PKM pk)
	{
		var entries = new List<MoveRecordEntry>();
		if (pk is IMoveShop8Mastery shop)
		{
			var permit = shop.Permit;
			var indexes = permit.RecordPermitIndexes;
			for (int i = 0; i < permit.RecordCountUsed; i++)
			{
				int index = i;
				entries.Add(new MoveRecordEntry(index, indexes[index],
					permit.IsRecordPermitted(index),
					() => shop.GetMasteredRecordFlag(index) || shop.GetPurchasedRecordFlag(index),
					v =>
					{
						shop.SetPurchasedRecordFlag(index, v);
						shop.SetMasteredRecordFlag(index, v);
					}));
			}
		}
		else if (pk is ITechRecord record)
		{
			var permit = record.Permit;
			var indexes = permit.RecordPermitIndexes;
			for (int i = 0; i < permit.RecordCountUsed; i++)
			{
				int index = i;
				entries.Add(new MoveRecordEntry(index, indexes[index],
					permit.IsRecordPermitted(index),
					() => record.GetMoveRecordFlag(index),
					v => record.SetMoveRecordFlag(index, v)));
			}
		}
		return entries;
	}

	/// <summary>
	/// Which stats can still be hyper-trained: a natural IV of 31 is
	/// already maxed, so 极限特训 cannot be applied to it. Display
	/// order H/A/B/C/D/S.
	/// </summary>
	public static bool[] HyperTrainableStats(PKM pk) =>
	[
		pk.IV_HP < 31, pk.IV_ATK < 31, pk.IV_DEF < 31,
		pk.IV_SPA < 31, pk.IV_SPD < 31, pk.IV_SPE < 31,
	];

	/// <summary>
	/// 一键回忆招式 (non-ZA): unlock everything relearnable in-game —
	/// TR record flags (SwSh/SV), move-shop purchased+mastered flags
	/// (Arceus), and suggested relearn slots (Gen6+). Returns a
	/// user-facing summary.
	/// </summary>
	public static string UnlockAllRelearn(PKM pk)
	{
		if (pk.Context == EntityContext.Gen9a)
			return "Z-A 用加强招式，没有回忆系统。";
		var parts = new List<string>();
		try
		{
			if (pk is IMoveShop8Mastery shop)
			{
				shop.SetMoveShopFlagsAll(pk);
				parts.Add("招式教学全部解锁");
			}
			else if (pk is ITechRecord record)
			{
				var la = new LegalityAnalysis(pk);
				record.SetRecordFlagsAll(la.Info.EvoChainsAllGens.Get(pk.Context));
				int count = 0;
				for (int i = 0; i < record.Permit.RecordCountUsed; i++)
					if (record.GetMoveRecordFlag(i))
						count++;
				parts.Add($"已解锁 {count} 个可回忆招式");
			}
		}
		catch { /* fall through to relearn slots */ }
		if (pk.Format >= 6)
		{
			try
			{
				var la = new LegalityAnalysis(pk);
				Span<ushort> relearn = stackalloc ushort[4];
				la.GetSuggestedRelearnMovesFromEncounter(relearn);
				pk.RelearnMove1 = relearn[0];
				pk.RelearnMove2 = relearn[1];
				pk.RelearnMove3 = relearn[2];
				pk.RelearnMove4 = relearn[3];
				parts.Add("遗传/回忆招式已填入");
			}
			catch { }
		}
		return parts.Count > 0
			? string.Join("，", parts) + "，可在游戏内回忆学过的招式。"
			: "这个版本没有可解锁的回忆招式系统。";
	}

	/// <summary>
	/// Items that may actually be obtained/held in this exact game, for
	/// one pouch: the pouch's candidate list (IItemStorage.GetItems --
	/// "can exist in the pouch", which includes unreleased/unobtainable
	/// IDs such as SV's Lumiose Galette 708 or SwSh's unreleased plates
	/// and Dynamax Crystals) filtered by IItemStorage.IsLegal (the
	/// desktop PKHeX give-all filter), a positive max count (drops e.g.
	/// Z-A's max-0 Colorful Screw / Cherished Ring (-)), and same-name
	/// variant dedupe (see IsBagVariantExcluded). Shared by 一键添加所有道具
	/// and the bag 添加道具 picker so both offer the same list.
	/// </summary>
	public static List<ushort> LegalBagItems(PlayerBag bag, InventoryType type,
		GameVersion version = GameVersion.Any, byte gender = 0)
	{
		var result = new List<ushort>();
		var seen = new HashSet<ushort>();
		foreach (var id in bag.Info.GetItems(type))
		{
			if (id == 0 || !seen.Add(id))
				continue;
			if (!bag.IsLegal(type, id, 1))
				continue;
			int max;
			try { max = bag.GetMaxCount(type, id); }
			catch { continue; }
			if (max <= 0 || IsBagVariantExcluded(bag, id, version, gender))
				continue;
			result.Add(id);
		}
		return result;
	}

	/// <summary>
	/// Same-name variant dedupe: several games list multiple IDs for one
	/// displayed item (fusion merge/split states, upgrade stages,
	/// gender/version variants, plush levels). Only the variant that is
	/// obtainable as the held state in this game version is kept; the
	/// others can never sit in the bag alongside it. Audited against
	/// every ItemStorage* list (all generations); groups not listed
	/// here (e.g. PLA Lost Satchel 1-5, Gen2/3 "???" IDs in old
	/// numbering) are distinct items that can coexist.
	/// </summary>
	private static bool IsBagVariantExcluded(PlayerBag bag, ushort id,
		GameVersion version, byte gender)
	{
		// Fusion split/used states: the merge variant is the one
		// obtained (628 DNA Splicers, 943/944 N-Solarizer/Lunarizer,
		// 1590 Reins of Unity); using it transforms it into the split
		// variant, so both can never be held at once.
		if (id is 629 or 945 or 946 or 1591)
			return true;
		switch (bag.Info)
		{
			case ItemStorage8SWSH:
				// Rotom Bike: keep Water Mode (1266); land mode and the
				// Sparkling White / Glistening Black skins replace it.
				// 1607 is a third Reins of Unity variant.
				return id is 1081 or 1585 or 1586 or 1607;
			case ItemStorage6XY:
				// Unused alternate-color Bike (713) / Holo Caster (714);
				// XY's are 450 / 641.
				return id is 713 or 714;
			case ItemStorage6AO:
				// Meteorite stages: keep the final (772). Contest
				// Costume is gender-specific (739 male / 740 female).
				return id is 729 or 751 or 771 || id == (gender == 1 ? 739 : 740);
			case ItemStorage5BW or ItemStorage5B2W2:
				// Xtransceiver (621 M / 626 F) and, in B2W2, Dropped
				// Item (636 M / 637 F) are gender-specific.
				return id == (gender == 1 ? 621 : 626)
					|| id == (gender == 1 ? 636 : 637);
			case ItemStorage7GG:
				// Leaf Letter is version-specific (894 GP / 895 GE).
				return id == (version == GameVersion.GE ? 894 : 895);
			case ItemStorage9SV:
				// Second Scarlet/Violet Book copies (2555/2556) are
				// variants of the story books (1834/1835). The book,
				// ride-legendary ball and Academy picnic set are
				// version-specific (Scarlet vs Violet).
				if (id is 2555 or 2556)
					return true;
				return version == GameVersion.VL
					? id is 1834 or 1831 or 2313 or 2318 or 2323 or 2329 or 2418
					: id is 1835 or 1832 or 2314 or 2319 or 2324 or 2330 or 2419;
			case ItemStorage9ZA:
				// Canari Plush levels replace each other; keep Lv.3 of
				// each color (2622/2625/2628/2631/2634).
				return id is 2620 or 2621 or 2623 or 2624 or 2626 or 2627
					or 2629 or 2630 or 2632 or 2633;
			default:
				return false;
		}
	}

	/// <summary>
	/// 一键添加所有道具： fill every pouch with all items obtainable in
	/// this exact game version (LegalBagItems) at the pouch/item max
	/// count (PlayerBag.GetMaxCount rules, e.g. key items stay at 1).
	/// Pre-existing slots holding unobtainable or wrong-variant items
	/// are cleared so the result contains only legal variants; legal
	/// slots are topped up. Cramped pouches (more legal items than
	/// slots, e.g. Gen1-3) fill what fits. Per-pouch exceptions are
	/// counted, never thrown.
	/// </summary>
	public static (int Pouches, int FilledSlots, int Errors) AddAllItems(PlayerBag bag,
		GameVersion version = GameVersion.Any, byte gender = 0,
		InventoryType? onlyPouch = null, int quantity = 995)
	{
		int pouches = 0, filled = 0, errors = 0;
		foreach (var pouch in bag.Pouches)
		{
			if (pouch.Type is InventoryType.None or InventoryType.FreeSpace)
				continue;
			if (onlyPouch is { } only && pouch.Type != only)
				continue;
			try
			{
				var legal = LegalBagItems(bag, pouch.Type, version, gender);
				var legalSet = new HashSet<ushort>(legal);
				foreach (var item in pouch.Items)
				{
					if (item.Index != 0 && !legalSet.Contains((ushort)item.Index))
						item.Clear();
				}
				foreach (var id in legal)
					pouch.GiveItem(bag, id);
				// Set exactly the requested quantity, clamped per
				// item max (key items/TMs/mega stones stay 1); an
				// item whose max is 0 can never be held, clear it.
				foreach (var item in pouch.Items)
				{
					if (item.Index == 0 || item.Count <= 0)
						continue;
					int max;
					try { max = bag.GetMaxCount(pouch.Type, item.Index); }
					catch { max = bag.Clamp(pouch.Type, item.Index, quantity); }
					int target = Math.Min(Math.Max(quantity, 1), max);
					if (target <= 0)
						item.Clear();
					else
						item.Count = target;
				}
				pouches++;
				filled += pouch.Items.Count(it => it.Index != 0 && it.Count > 0);
			}
			catch { errors++; }
		}
		return (pouches, filled, errors);
	}

	/// <summary>
	/// Apply 定做 (custom) donut data: up to 3 flavor hashes and up to 8
	/// berries (+ name berry / sprite index), recalculate stars/calories/
	/// level boost from the berries, and stamp a creation time if the
	/// slot was empty (a zero timestamp reads as empty in-game).
	/// </summary>
	public static void ApplyCustomDonut(Donut9a donut, IReadOnlyList<ulong> flavors,
		IReadOnlyList<ushort> berries, ushort berryName, ushort spriteIndex)
	{
		donut.Flavor0 = flavors.Count > 0 ? flavors[0] : 0;
		donut.Flavor1 = flavors.Count > 1 ? flavors[1] : 0;
		donut.Flavor2 = flavors.Count > 2 ? flavors[2] : 0;
		donut.Berry1 = berries.Count > 0 ? berries[0] : (ushort)0;
		donut.Berry2 = berries.Count > 1 ? berries[1] : (ushort)0;
		donut.Berry3 = berries.Count > 2 ? berries[2] : (ushort)0;
		donut.Berry4 = berries.Count > 3 ? berries[3] : (ushort)0;
		donut.Berry5 = berries.Count > 4 ? berries[4] : (ushort)0;
		donut.Berry6 = berries.Count > 5 ? berries[5] : (ushort)0;
		donut.Berry7 = berries.Count > 6 ? berries[6] : (ushort)0;
		donut.Berry8 = berries.Count > 7 ? berries[7] : (ushort)0;
		donut.BerryName = berryName;
		donut.Donut = spriteIndex;
		donut.RecalculateDonutStats();
		if (donut.MillisecondsSince1970 == 0)
		{
			var now = DateTime.Now;
			donut.MillisecondsSince1970 = (ulong)(now - Donut9a.Epoch).TotalMilliseconds;
			try { donut.DateTime1900.Timestamp = now; } catch { }
		}
	}

	/// <summary>Localized donut flavor label by DonutInfo.Flavors index.</summary>
	public static string DonutFlavorName(int index)
	{
		if (index < 0 || index >= DonutInfo.Flavors.Count)
			return "（无）";
		var localized = Safe(Zh.donutFlavor, index, "");
		return string.IsNullOrEmpty(localized) ? DonutInfo.Flavors[index].Name : localized;
	}

	/// <summary>DonutInfo.Flavors index for a stored flavor hash, or -1.</summary>
	public static int DonutFlavorIndex(ulong hash)
	{
		if (hash == 0)
			return -1;
		for (int i = 0; i < DonutInfo.Flavors.Count; i++)
		{
			if (DonutInfo.Flavors[i].Hash == hash)
				return i;
		}
		return -1;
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
		// Feathers map to their exact wing sprites, not the vitamins
		// (one-to-one icons; v0.3.18 audit).
		["health-feather"] = "health-wing",
		["muscle-feather"] = "muscle-wing",
		["resist-feather"] = "resist-wing",
		["genius-feather"] = "genius-wing",
		["clever-feather"] = "clever-wing",
		["swift-feather"] = "swift-wing",
		["pretty-feather"] = "pretty-wing",
		["lunar-feather"] = "lunar-wing",
		["silver-feather"] = "silver-wing",
		["rainbow-feather"] = "rainbow-wing",
		["bike"] = "mach-bike",
	};

	private static readonly Dictionary<int, string?> ItemSlugCache = new();

	public static string? ItemSlug(int itemId)
	{
		lock (ItemSlugCache)
		{
			if (ItemSlugCache.TryGetValue(itemId, out var cached))
				return cached;
		}
		var slug = ComputeItemSlug(itemId);
		lock (ItemSlugCache)
			ItemSlugCache[itemId] = slug;
		return slug;
	}

	private static string? ComputeItemSlug(int itemId)
	{
		if (itemId <= 0 || itemId >= En.itemlist.Length)
			return null;
		var name = En.itemlist[itemId];
		if (string.IsNullOrWhiteSpace(name) || name is "???" or "---")
			return null;
		// SwSh curry star ingredients (★And458 etc.) share the star
		// sprite; without this they showed the candy placeholder.
		if (name.StartsWith('★'))
			return "star-piece";
		int cut = name.IndexOfAny(['(', '[']);
		if (cut > 0)
			name = name[..cut].Trim();
		var slug = Slugify(name);
		if (slug.Length == 0)
			return null;
		if (SlugExceptions.TryGetValue(slug, out var mapped))
			return mapped;
		// Z-Crystals are stored as "{name}-z--held" in PokeAPI sprites.
		// Only *-ium Z crystals: mega stones like Absolite Z keep their
		// plain slug (v0.3.18 audit; absolite-z.png is the HD sprite).
		if (slug.EndsWith("ium-z", StringComparison.Ordinal))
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
			if (la.Valid || IsOnlyCustomGiftDbGap(pk, la))
				return lines;
			// zh-Hans localization loads embedded JSON resources; if that
			// ever fails on device (culture/trimming), fall back to English
			// reasons instead of losing the detail entirely.
			LegalityLocalizationContext ctx;
			try { ctx = LegalityLocalizationContext.Create(la, "zh-Hans"); }
			catch { ctx = LegalityLocalizationContext.Create(la, "en"); }
			foreach (var result in la.Results)
			{
				if (result.Valid || IsCustomGiftDbGap(pk, result))
					continue;
				try
				{
					var line = ctx.Humanize(result);
					// Result=Error is PKHeX.Core's swallowed-exception
					// placeholder ("非法：内部错误。"); tag it with the
					// verifier identifier so a screenshot pinpoints which
					// check threw on device.
					if (result.Result == LegalityCheckResultCode.Error)
						line += $" [{result.Identifier}]";
					lines.Add(line);
				}
				catch (Exception ex)
				{
					lines.Add($"{result.Identifier}/{result.Result}：{ex.GetType().Name} {ex.Message}");
				}
			}
			if (lines.Count == 0)
				lines.Add($"合法性未通过（无详细原因，Parsed={la.Parsed}）");
		}
		catch (Exception ex)
		{
			lines.Add($"合法性检查失败：{ex.GetType().Name}：{ex.Message}");
		}
		return lines;
	}

	// ---- Database search (encounter / mystery gift) + learnable moves ----
	// Pure PKHeX.Core logic (no MAUI) so SmokeTest can exercise it.

	/// <summary>pkhex.cn-style database query conditions.</summary>
	public sealed class DbFilters
	{
		/// <summary>null = any, true = shiny only, false = non-shiny only.</summary>
		public bool? ShinyOnly { get; set; }
		/// <summary>null = any, true = egg only, false = non-egg only.</summary>
		public bool? EggOnly { get; set; }
		/// <summary>0 = any species.</summary>
		public ushort Species { get; set; }
		/// <summary>Required moves (0 = any), up to 4.</summary>
		public ushort[] Moves { get; set; } = [0, 0, 0, 0];
		/// <summary>null = any source version.</summary>
		public GameVersion? Version { get; set; }
		public bool IncludeEgg { get; set; } = true;
		public bool IncludeGift { get; set; } = true;

		public DbFilters Clone() => new()
		{
			ShinyOnly = ShinyOnly, EggOnly = EggOnly, Species = Species,
			Moves = (ushort[])Moves.Clone(), Version = Version,
			IncludeEgg = IncludeEgg, IncludeGift = IncludeGift,
		};

		public bool IsDefault => ShinyOnly is null && EggOnly is null && Species == 0
			&& Moves.All(m => m == 0) && Version is null && IncludeEgg && IncludeGift;

		public string Describe()
		{
			if (IsDefault)
				return "任意";
			var parts = new List<string>();
			if (Species != 0) parts.Add(SpeciesName(Species));
			if (ShinyOnly is { } s) parts.Add(s ? "闪光" : "非闪光");
			if (EggOnly is { } e) parts.Add(e ? "蛋" : "非蛋");
			foreach (var m in Moves.Where(m => m != 0)) parts.Add(Move(m));
			if (Version is { } v) parts.Add(VersionName(v));
			if (!IncludeEgg) parts.Add("不含蛋");
			if (!IncludeGift) parts.Add("不含配信");
			return string.Join(" · ", parts);
		}

		private static string SpeciesName(ushort species) => Names.Species(species);
	}

	private static readonly EntityContext[] AllContexts =
	[
		EntityContext.Gen1, EntityContext.Gen2, EntityContext.Gen3, EntityContext.Gen4,
		EntityContext.Gen5, EntityContext.Gen6, EntityContext.Gen7, EntityContext.Gen7b,
		EntityContext.Gen8, EntityContext.Gen8a, EntityContext.Gen8b,
		EntityContext.Gen9, EntityContext.Gen9a,
	];

	private static readonly Dictionary<EntityContext, SaveFile?> BlankCache = new();

	private static SaveFile? BlankFor(EntityContext context)
	{
		lock (BlankCache)
		{
			if (BlankCache.TryGetValue(context, out var cached))
				return cached;
			SaveFile? sav;
			try { sav = BlankSaveFile.Get(context, "PKHeX", LanguageID.ChineseS); }
			catch { sav = null; }
			BlankCache[context] = sav;
			return sav;
		}
	}

	/// <summary>Species whose Chinese name contains the query (prefix matches first).</summary>
	public static List<ushort> SpeciesSuggestions(string query, int max = 12)
	{
		query = query.Trim();
		var result = new List<ushort>();
		if (query.Length == 0)
			return result;
		if (ushort.TryParse(query, out var id) && id >= 1 && id < Zh.specieslist.Length)
			result.Add(id);
		int limit = Zh.specieslist.Length - 1;
		for (ushort i = 1; i <= limit && result.Count < max; i++)
		{
			if (Species(i).StartsWith(query, StringComparison.OrdinalIgnoreCase) && !result.Contains(i))
				result.Add(i);
		}
		for (ushort i = 1; i <= limit && result.Count < max; i++)
		{
			if (Species(i).Contains(query, StringComparison.OrdinalIgnoreCase) && !result.Contains(i))
				result.Add(i);
		}
		return result;
	}

	private static bool PassesFilters(IEncounterTemplate enc, DbFilters f)
	{
		if (f.ShinyOnly is { } shiny && !ShinyFilterPasses(enc.Shiny, shiny))
			return false;
		if (f.EggOnly is { } egg && enc.IsEgg != egg)
			return false;
		if (!f.IncludeEgg && enc.IsEgg)
			return false;
		if (!f.IncludeGift && enc is MysteryGift)
			return false;
		if (f.Version is { } version && enc.Version != version)
			return false;
		return true;
	}

	private static string EncounterKey(IEncounterable enc)
	{
		int location = enc is ILocation loc ? loc.Location : -1;
		// Ignore moveset differences: slot tables repeat the same
		// version/location/level with many move variants.
		// Alpha is part of the key: an alpha and a non-alpha encounter at
		// the same location/level are distinct results and both must show.
		return $"{enc.GetType().Name}|{enc.Species}|{enc.Form}|{enc.Version}|{location}|{enc.LevelMin}-{enc.LevelMax}|{enc.Shiny}|{enc.IsEgg}|{(IsAlphaEncounter(enc) ? "alpha" : "")}";
	}

	/// <summary>
	/// Encounter search across ALL generations/versions (not just the loaded
	/// save's generation), deduped. Optionally includes mystery gifts.
	/// </summary>
	public static List<IEncounterable> SearchEncounters(IReadOnlyList<ushort> speciesList, DbFilters filters, int maxResults = 300)
	{
		var requiredMoves = filters.Moves.Where(m => m != 0).ToArray();
		var seen = new HashSet<string>();
		var results = new List<IEncounterable>();

		void Add(IEncounterable enc)
		{
			if (results.Count >= maxResults || !PassesFilters(enc, filters))
				return;
			if (seen.Add(EncounterKey(enc)))
				results.Add(enc);
		}

		foreach (var species in speciesList)
		{
			if (filters.Species != 0 && species != filters.Species)
				continue;
			foreach (var context in AllContexts)
			{
				if (results.Count >= maxResults)
					break;
				if (filters.Version is { } v && v.Context != context)
					continue;
				var blank = BlankFor(context);
				if (blank is null || species > blank.MaxSpeciesID)
					continue;
				PKM template;
				try
				{
					template = blank.BlankPKM;
					template.Species = species;
					template.Form = 0;
					template.Language = (int)LanguageID.ChineseS;
					try { template.SetGender(template.GetSaneGender()); } catch { }
				}
				catch { continue; }

				try
				{
					var versions = filters.Version is { } fv
						? new[] { fv }
						: GameUtil.GetVersionsInGeneration(context, template.Version);
					foreach (var enc in EncounterMovesetGenerator.GenerateEncounters(
						template, requiredMoves.AsMemory(), versions))
					{
						Add(enc);
						if (results.Count >= maxResults)
							break;
					}
				}
				catch { /* some context/species combos throw; keep searching */ }
			}

			if (filters.IncludeGift && results.Count < maxResults)
			{
				foreach (var gift in AllGifts())
				{
					if (gift.Species != species)
						continue;
					if (requiredMoves.Length > 0 && !requiredMoves.All(m => GiftMoves(gift).Contains(m)))
						continue;
					Add(gift);
					if (results.Count >= maxResults)
						break;
				}
			}
		}

		return results
			.OrderBy(e => e.Generation)
			.ThenBy(e => e.Version.ToString())
			.ThenBy(e => e.LevelMin)
			.ThenBy(e => IsAlphaEncounter(e))
			.ToList();
	}

	private static List<MysteryGift>? _allGifts;

	/// <summary>
	/// Every mystery gift in the database, plus gifts PKHeX.Core
	/// 26.12.2 does not carry yet (see ShinyYveltalGift).
	/// </summary>
	public static List<MysteryGift> AllGifts()
	{
		if (_allGifts is not null)
			return _allGifts;
		var gifts = EncounterEvent.GetAllEvents().ToList();
		if (!gifts.OfType<WA9>().Any(g => g.CardID == 1614 && g.Species == 717))
		{
			var yveltal = ShinyYveltalGift(gifts);
			if (yveltal is not null)
				gifts.Add(yveltal);
		}
		return _allGifts = gifts;
	}

	/// <summary>
	/// Z-A shiny Yveltal gift (WA9 CardID 1614), verified from the
	/// user's .pa9: Lv.100, Modest, IV 31/20/31/31/31/31, OT
	/// Kalos/卡洛斯， TID 261210, Cherish Ball, fateful, moves
	/// Oblivion Wing / Dark Pulse / Heat Wave / Hurricane. Core
	/// 26.12.2 has the sibling Shiny Xerneas (1613) but not this
	/// card, so clone that template and change only the fields
	/// above (CardTitleIndex 7 renders "Shiny Yveltal Gift" and
	/// the OT language slots carry over unchanged).
	/// </summary>
	public static WA9? ShinyYveltalGift(IEnumerable<MysteryGift>? gifts = null)
	{
		var xerneas = (gifts ?? EncounterEvent.GetAllEvents())
			.OfType<WA9>().FirstOrDefault(g => g.CardID == 1613 && g.Species == 716);
		if (xerneas is null)
			return null;
		var gift = new WA9(xerneas.Data.ToArray());
		gift.CardID = 1614;
		gift.Species = 717; // Yveltal 伊裴尔塔尔
		gift.DisplayTID = 261210;
		gift.DisplaySID = 1614;
		gift.Move1 = 613; // 归天之翼
		gift.Move2 = 399; // 恶之波动
		gift.Move3 = 257; // 热风
		gift.Move4 = 542; // 暴风
		return gift;
	}

	/// <summary>
	/// True when this PA9 matches the fixed origin data of the
	/// Z-A shiny Yveltal gift above. Fields a player can legitimately
	/// change after receipt (moves, EVs, held item, nickname,
	/// friendship, ribbons/marks, hyper training the 20 Atk IV)
	/// are not part of the identity check.
	/// </summary>
	public static bool IsShinyYveltalGift(PKM pk)
	{
		if (pk is not PA9 || pk.Species != 717 || pk.Form != 0
			|| pk.Version != GameVersion.ZA || !pk.IsShiny || pk.ShinyXor != 0
			|| pk.CurrentLevel != 100 || pk.MetLevel != 100 || pk.MetLocation != 40001
			|| !pk.FatefulEncounter || pk.Ball != (byte)global::PKHeX.Core.Ball.Cherish
			|| pk.Nature != Nature.Modest || pk.Ability != 186 || pk.Gender != 2
			|| pk.GetDisplayTID() != 261210 || pk.GetDisplaySID() != 0)
			return false;
		if (pk.OriginalTrainerName is not ("Kalos" or "卡洛斯" or "カロス"))
			return false;
		bool atkOk = pk.IV_ATK == 20 || (pk.IV_ATK == 31 && pk is IHyperTrain ht && ht.HT_ATK);
		return atkOk && pk.IV_HP == 31 && pk.IV_DEF == 31
			&& pk.IV_SPA == 31 && pk.IV_SPD == 31 && pk.IV_SPE == 31;
	}

	// Core has no WA9 1614 template, so its legality analysis can
	// only report the gift as not found / fateful-invalid. Those two
	// results are the database gap, not a problem with the Pokémon;
	// every other invalid result still counts normally.
	private static bool IsCustomGiftDbGap(PKM pk, CheckResult result)
		=> IsShinyYveltalGift(pk)
			&& ((result.Identifier == CheckIdentifier.Encounter
					&& result.Result == LegalityCheckResultCode.EncGiftNotFound)
				|| (result.Identifier == CheckIdentifier.Fateful
					&& result.Result == LegalityCheckResultCode.FatefulInvalid));

	private static bool IsOnlyCustomGiftDbGap(PKM pk, LegalityAnalysis la)
		=> IsShinyYveltalGift(pk)
			&& la.Results.Where(r => !r.Valid).All(r => IsCustomGiftDbGap(pk, r));

	public static ushort[] GiftMoves(MysteryGift gift)
	{
		try
		{
			var m = gift.Moves;
			return [m.Move1, m.Move2, m.Move3, m.Move4];
		}
		catch { return [0, 0, 0, 0]; }
	}

	/// <summary>Mystery-gift search over the full database with filters.</summary>
	public static List<MysteryGift> SearchGifts(string query, DbFilters filters, int maxResults = 300)
	{
		query = query.Trim();
		var requiredMoves = filters.Moves.Where(m => m != 0).ToArray();
		return AllGifts()
			.Where(g => query.Length == 0
				|| Species(g.Species).Contains(query, StringComparison.OrdinalIgnoreCase)
				|| g.Species.ToString() == query
				|| g.CardTitle.Contains(query, StringComparison.OrdinalIgnoreCase))
			.Where(g => filters.Species == 0 || g.Species == filters.Species)
			.Where(g => PassesFilters(g, filters))
			.Where(g => requiredMoves.Length == 0 || requiredMoves.All(m => GiftMoves(g).Contains(m)))
			.Take(maxResults)
			.ToList();
	}

	/// <summary>Full detail lines for a mystery gift card.</summary>
	public static List<string> GiftDetailLines(MysteryGift gift)
	{
		var lines = new List<string>();
		try { lines.Add(gift.CardHeader); } catch { }
		var moves = GiftMoves(gift).Where(m => m != 0).Select(Move);
		var moveText = string.Join(" / ", moves);
		if (moveText.Length > 0)
			lines.Add(moveText);
		lines.Add($"版本：{VersionName(gift.Version)} · 第{gift.Generation}世代 · Lv.{gift.Level}");
		try
		{
			if (!string.IsNullOrWhiteSpace(gift.OriginalTrainerName))
				lines.Add($"OT：{gift.OriginalTrainerName} · TID {gift.DisplayTID} · SID {gift.DisplaySID}");
		}
		catch { }
		if (gift is INatureReadOnly nature && (int)nature.Nature < 25)
			lines.Add($"性格：{NatureName((int)nature.Nature)}");
		try
		{
			if (gift.HeldItem > 0)
				lines.Add($"携带道具：{Item(gift.HeldItem)}");
		}
		catch { }
		try
		{
			if (gift.Ball > 0)
				lines.Add($"精灵球：{Ball(gift.Ball)}");
		}
		catch { }
		var ribbons = GiftRibbons(gift);
		if (ribbons.Count > 0)
			lines.Add($"缎带：{string.Join("、", ribbons)}");
		try
		{
			Span<int> ivs = stackalloc int[6];
			gift.GetIVs(ivs);
			if (ivs.ToArray().Any(v => v <= 31))
				lines.Add("个体值：" + string.Join("/", ivs.ToArray().Select(v => v > 31 ? "随机" : v.ToString())));
		}
		catch { }
		if (gift.IsEgg)
			lines.Add("蛋配信");
		if (ShinyLabel(gift.Shiny) is { Length: > 0 } shinyLabel)
			lines.Add(shinyLabel);
		return lines;
	}

	private static List<string> GiftRibbons(MysteryGift gift)
	{
		var ribbons = new List<string>();
		if (gift is IRibbonSetEvent3 e3)
		{
			if (e3.RibbonEarth) ribbons.Add("地球缎带");
			if (e3.RibbonNational) ribbons.Add("国家缎带");
			if (e3.RibbonCountry) ribbons.Add("国别缎带");
			if (e3.RibbonWorld) ribbons.Add("世界缎带");
			if (e3.RibbonChampionBattle) ribbons.Add("对战冠军缎带");
			if (e3.RibbonChampionRegional) ribbons.Add("地区冠军缎带");
			if (e3.RibbonChampionNational) ribbons.Add("全国冠军缎带");
		}
		if (gift is IRibbonSetEvent4 e4)
		{
			if (e4.RibbonClassic) ribbons.Add("经典缎带");
			if (e4.RibbonWishing) ribbons.Add("许愿缎带");
			if (e4.RibbonPremier) ribbons.Add("珍贵缎带");
			if (e4.RibbonEvent) ribbons.Add("活动缎带");
			if (e4.RibbonBirthday) ribbons.Add("生日缎带");
			if (e4.RibbonSpecial) ribbons.Add("特别缎带");
			if (e4.RibbonChampionWorld) ribbons.Add("世界冠军缎带");
			if (e4.RibbonSouvenir) ribbons.Add("纪念缎带");
		}
		return ribbons;
	}

	/// <summary>Detail lines for an encounter card (version/location/level/moves).</summary>
	public static List<string> EncounterDetailLines(IEncounterable enc)
	{
		if (enc is MysteryGift gift)
			return GiftDetailLines(gift);
		var lines = new List<string>();
		try
		{
			var text = enc.GetTextLines(false, "zh-Hans");
			lines.AddRange(text.Skip(1));
		}
		catch { }
		if (lines.Count == 0)
		{
			lines.Add($"版本：{VersionName(enc.Version)} · 第{enc.Generation}世代");
			lines.Add(enc.LevelMin == enc.LevelMax ? $"等级：{enc.LevelMin}" : $"等级范围：{enc.LevelMin}-{enc.LevelMax}");
			if (enc.IsEgg)
				lines.Add("蛋");
		}
		if (enc.IsEgg && !lines.Any(l => l.Contains("蛋生")))
			lines.Insert(0, "蛋生");
		if (IsAlphaEncounter(enc)
			&& !lines.Any(l => l.Contains("头目") || l.Contains("Alpha")))
			lines.Insert(0, "头目宝可梦");
		if (ShinyLabel(enc.Shiny) is { Length: > 0 } shinyLabel
			&& !lines.Any(l => l.Contains("闪光")))
			lines.Add(shinyLabel);
		return lines;
	}

	/// <summary>
	/// Moves this Pokémon can legally learn in its generation/form
	/// (level-up / TM / egg / tutor / encounter), via LearnPossible.
	/// Index = move ID. Empty array on failure.
	/// </summary>
	public static bool[] LearnableMoves(PKM pk, SaveFile? sav)
	{
		try
		{
			var la = sav is null
				? new LegalityAnalysis(pk)
				: new LegalityAnalysis(pk, sav.Personal);
			var result = new bool[pk.MaxMoveID + 1];
			LearnPossible.Get(pk, la.Info.EncounterOriginal, la.Info.EvoChainsAllGens, result, MoveSourceType.All);
			return result;
		}
		catch
		{
			return [];
		}
	}

	// ---- 奖章 (ribbons, all generations) ----

	/// <summary>One ribbon this PKM type can carry. Get/Set take the PKM so
	/// legality probing can apply the ribbon to a clone. Count ribbons
	/// (memory/contest counts) toggle between 0 and MaxCount.</summary>
	public sealed record RibbonEntry(string Property, string Group,
		Func<PKM, bool> Get, Action<PKM, bool> Set, int MaxCount = 0)
	{
		public bool IsCount => MaxCount > 0;
		/// <summary>RibbonIcons key: property suffix lowercased.</summary>
		public string IconKey => Property.StartsWith("RibbonCountG3", StringComparison.Ordinal)
			? Property["RibbonCount".Length..].ToLowerInvariant() + "master"
			: Property["Ribbon".Length..].ToLowerInvariant();
	}

	/// <summary>Localized ribbon display name (zh-Hans), property name fallback.</summary>
	public static string RibbonName(string property)
	{
		try
		{
			if (Zh.Ribbons.GetNameSafe(property, out var name) && !string.IsNullOrEmpty(name))
				return name;
		}
		catch { }
		return property;
	}

	/// <summary>
	/// Every ribbon (not mark) the PKM's format can store, grouped by the
	/// generation that introduced it. A transferred Pokémon therefore lists
	/// earlier-generation ribbons too (e.g. Emerald Mew in Gen8 keeps its
	/// Gen3/4 event ribbons). Explicit IRibbonSet* interfaces instead of
	/// reflection so iOS trimming cannot strip the accessors.
	/// </summary>
	public static List<RibbonEntry> RibbonEntries(PKM pk)
	{
		var list = new List<RibbonEntry>();
		void Add<T>(string group, string property, Func<T, bool> get, Action<T, bool> set)
			where T : class
		{
			if (pk is T)
				list.Add(new RibbonEntry(property, group,
					p => p is T t && get(t),
					(p, v) => { if (p is T t) set(t, v); }));
		}
		void AddCount<T>(string group, string property, Func<T, byte> get,
			Action<T, byte> set, int maxCount) where T : class
		{
			if (pk is T)
				list.Add(new RibbonEntry(property, group,
					p => p is T t && get(t) > 0,
					(p, v) => { if (p is T t) set(t, v ? (byte)maxCount : (byte)0); },
					maxCount));
		}
		Add<IRibbonSetCommon3>("第3世代", nameof(IRibbonSetCommon3.RibbonChampionG3), x => x.RibbonChampionG3, (x, v) => x.RibbonChampionG3 = v);
		Add<IRibbonSetCommon3>("第3世代", nameof(IRibbonSetCommon3.RibbonArtist), x => x.RibbonArtist, (x, v) => x.RibbonArtist = v);
		Add<IRibbonSetCommon3>("第3世代", nameof(IRibbonSetCommon3.RibbonEffort), x => x.RibbonEffort, (x, v) => x.RibbonEffort = v);
		Add<IRibbonSetEvent3>("第3世代", nameof(IRibbonSetEvent3.RibbonEarth), x => x.RibbonEarth, (x, v) => x.RibbonEarth = v);
		Add<IRibbonSetEvent3>("第3世代", nameof(IRibbonSetEvent3.RibbonNational), x => x.RibbonNational, (x, v) => x.RibbonNational = v);
		Add<IRibbonSetEvent3>("第3世代", nameof(IRibbonSetEvent3.RibbonCountry), x => x.RibbonCountry, (x, v) => x.RibbonCountry = v);
		Add<IRibbonSetEvent3>("第3世代", nameof(IRibbonSetEvent3.RibbonWorld), x => x.RibbonWorld, (x, v) => x.RibbonWorld = v);
		Add<IRibbonSetEvent3>("第3世代", nameof(IRibbonSetEvent3.RibbonChampionBattle), x => x.RibbonChampionBattle, (x, v) => x.RibbonChampionBattle = v);
		Add<IRibbonSetEvent3>("第3世代", nameof(IRibbonSetEvent3.RibbonChampionRegional), x => x.RibbonChampionRegional, (x, v) => x.RibbonChampionRegional = v);
		Add<IRibbonSetEvent3>("第3世代", nameof(IRibbonSetEvent3.RibbonChampionNational), x => x.RibbonChampionNational, (x, v) => x.RibbonChampionNational = v);
		Add<IRibbonSetUnique3>("第3世代", nameof(IRibbonSetUnique3.RibbonWinning), x => x.RibbonWinning, (x, v) => x.RibbonWinning = v);
		Add<IRibbonSetUnique3>("第3世代", nameof(IRibbonSetUnique3.RibbonVictory), x => x.RibbonVictory, (x, v) => x.RibbonVictory = v);
		AddCount<IRibbonSetOnly3>("第3世代", nameof(IRibbonSetOnly3.RibbonCountG3Cool), x => x.RibbonCountG3Cool, (x, v) => x.RibbonCountG3Cool = v, 4);
		AddCount<IRibbonSetOnly3>("第3世代", nameof(IRibbonSetOnly3.RibbonCountG3Beauty), x => x.RibbonCountG3Beauty, (x, v) => x.RibbonCountG3Beauty = v, 4);
		AddCount<IRibbonSetOnly3>("第3世代", nameof(IRibbonSetOnly3.RibbonCountG3Cute), x => x.RibbonCountG3Cute, (x, v) => x.RibbonCountG3Cute = v, 4);
		AddCount<IRibbonSetOnly3>("第3世代", nameof(IRibbonSetOnly3.RibbonCountG3Smart), x => x.RibbonCountG3Smart, (x, v) => x.RibbonCountG3Smart = v, 4);
		AddCount<IRibbonSetOnly3>("第3世代", nameof(IRibbonSetOnly3.RibbonCountG3Tough), x => x.RibbonCountG3Tough, (x, v) => x.RibbonCountG3Tough = v, 4);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonChampionSinnoh), x => x.RibbonChampionSinnoh, (x, v) => x.RibbonChampionSinnoh = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonAlert), x => x.RibbonAlert, (x, v) => x.RibbonAlert = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonShock), x => x.RibbonShock, (x, v) => x.RibbonShock = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonDowncast), x => x.RibbonDowncast, (x, v) => x.RibbonDowncast = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonCareless), x => x.RibbonCareless, (x, v) => x.RibbonCareless = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonRelax), x => x.RibbonRelax, (x, v) => x.RibbonRelax = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonSnooze), x => x.RibbonSnooze, (x, v) => x.RibbonSnooze = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonSmile), x => x.RibbonSmile, (x, v) => x.RibbonSmile = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonGorgeous), x => x.RibbonGorgeous, (x, v) => x.RibbonGorgeous = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonRoyal), x => x.RibbonRoyal, (x, v) => x.RibbonRoyal = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonGorgeousRoyal), x => x.RibbonGorgeousRoyal, (x, v) => x.RibbonGorgeousRoyal = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonFootprint), x => x.RibbonFootprint, (x, v) => x.RibbonFootprint = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonRecord), x => x.RibbonRecord, (x, v) => x.RibbonRecord = v);
		Add<IRibbonSetCommon4>("第4世代", nameof(IRibbonSetCommon4.RibbonLegend), x => x.RibbonLegend, (x, v) => x.RibbonLegend = v);
		Add<IRibbonSetEvent4>("第4世代", nameof(IRibbonSetEvent4.RibbonClassic), x => x.RibbonClassic, (x, v) => x.RibbonClassic = v);
		Add<IRibbonSetEvent4>("第4世代", nameof(IRibbonSetEvent4.RibbonWishing), x => x.RibbonWishing, (x, v) => x.RibbonWishing = v);
		Add<IRibbonSetEvent4>("第4世代", nameof(IRibbonSetEvent4.RibbonPremier), x => x.RibbonPremier, (x, v) => x.RibbonPremier = v);
		Add<IRibbonSetEvent4>("第4世代", nameof(IRibbonSetEvent4.RibbonEvent), x => x.RibbonEvent, (x, v) => x.RibbonEvent = v);
		Add<IRibbonSetEvent4>("第4世代", nameof(IRibbonSetEvent4.RibbonBirthday), x => x.RibbonBirthday, (x, v) => x.RibbonBirthday = v);
		Add<IRibbonSetEvent4>("第4世代", nameof(IRibbonSetEvent4.RibbonSpecial), x => x.RibbonSpecial, (x, v) => x.RibbonSpecial = v);
		Add<IRibbonSetEvent4>("第4世代", nameof(IRibbonSetEvent4.RibbonChampionWorld), x => x.RibbonChampionWorld, (x, v) => x.RibbonChampionWorld = v);
		Add<IRibbonSetEvent4>("第4世代", nameof(IRibbonSetEvent4.RibbonSouvenir), x => x.RibbonSouvenir, (x, v) => x.RibbonSouvenir = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonAbility), x => x.RibbonAbility, (x, v) => x.RibbonAbility = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonAbilityGreat), x => x.RibbonAbilityGreat, (x, v) => x.RibbonAbilityGreat = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonAbilityDouble), x => x.RibbonAbilityDouble, (x, v) => x.RibbonAbilityDouble = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonAbilityMulti), x => x.RibbonAbilityMulti, (x, v) => x.RibbonAbilityMulti = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonAbilityPair), x => x.RibbonAbilityPair, (x, v) => x.RibbonAbilityPair = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonAbilityWorld), x => x.RibbonAbilityWorld, (x, v) => x.RibbonAbilityWorld = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3Cool), x => x.RibbonG3Cool, (x, v) => x.RibbonG3Cool = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3CoolSuper), x => x.RibbonG3CoolSuper, (x, v) => x.RibbonG3CoolSuper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3CoolHyper), x => x.RibbonG3CoolHyper, (x, v) => x.RibbonG3CoolHyper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3CoolMaster), x => x.RibbonG3CoolMaster, (x, v) => x.RibbonG3CoolMaster = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3Beauty), x => x.RibbonG3Beauty, (x, v) => x.RibbonG3Beauty = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3BeautySuper), x => x.RibbonG3BeautySuper, (x, v) => x.RibbonG3BeautySuper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3BeautyHyper), x => x.RibbonG3BeautyHyper, (x, v) => x.RibbonG3BeautyHyper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3BeautyMaster), x => x.RibbonG3BeautyMaster, (x, v) => x.RibbonG3BeautyMaster = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3Cute), x => x.RibbonG3Cute, (x, v) => x.RibbonG3Cute = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3CuteSuper), x => x.RibbonG3CuteSuper, (x, v) => x.RibbonG3CuteSuper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3CuteHyper), x => x.RibbonG3CuteHyper, (x, v) => x.RibbonG3CuteHyper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3CuteMaster), x => x.RibbonG3CuteMaster, (x, v) => x.RibbonG3CuteMaster = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3Smart), x => x.RibbonG3Smart, (x, v) => x.RibbonG3Smart = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3SmartSuper), x => x.RibbonG3SmartSuper, (x, v) => x.RibbonG3SmartSuper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3SmartHyper), x => x.RibbonG3SmartHyper, (x, v) => x.RibbonG3SmartHyper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3SmartMaster), x => x.RibbonG3SmartMaster, (x, v) => x.RibbonG3SmartMaster = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3Tough), x => x.RibbonG3Tough, (x, v) => x.RibbonG3Tough = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3ToughSuper), x => x.RibbonG3ToughSuper, (x, v) => x.RibbonG3ToughSuper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3ToughHyper), x => x.RibbonG3ToughHyper, (x, v) => x.RibbonG3ToughHyper = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG3ToughMaster), x => x.RibbonG3ToughMaster, (x, v) => x.RibbonG3ToughMaster = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4Cool), x => x.RibbonG4Cool, (x, v) => x.RibbonG4Cool = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4CoolGreat), x => x.RibbonG4CoolGreat, (x, v) => x.RibbonG4CoolGreat = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4CoolUltra), x => x.RibbonG4CoolUltra, (x, v) => x.RibbonG4CoolUltra = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4CoolMaster), x => x.RibbonG4CoolMaster, (x, v) => x.RibbonG4CoolMaster = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4Beauty), x => x.RibbonG4Beauty, (x, v) => x.RibbonG4Beauty = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4BeautyGreat), x => x.RibbonG4BeautyGreat, (x, v) => x.RibbonG4BeautyGreat = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4BeautyUltra), x => x.RibbonG4BeautyUltra, (x, v) => x.RibbonG4BeautyUltra = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4BeautyMaster), x => x.RibbonG4BeautyMaster, (x, v) => x.RibbonG4BeautyMaster = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4Cute), x => x.RibbonG4Cute, (x, v) => x.RibbonG4Cute = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4CuteGreat), x => x.RibbonG4CuteGreat, (x, v) => x.RibbonG4CuteGreat = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4CuteUltra), x => x.RibbonG4CuteUltra, (x, v) => x.RibbonG4CuteUltra = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4CuteMaster), x => x.RibbonG4CuteMaster, (x, v) => x.RibbonG4CuteMaster = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4Smart), x => x.RibbonG4Smart, (x, v) => x.RibbonG4Smart = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4SmartGreat), x => x.RibbonG4SmartGreat, (x, v) => x.RibbonG4SmartGreat = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4SmartUltra), x => x.RibbonG4SmartUltra, (x, v) => x.RibbonG4SmartUltra = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4SmartMaster), x => x.RibbonG4SmartMaster, (x, v) => x.RibbonG4SmartMaster = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4Tough), x => x.RibbonG4Tough, (x, v) => x.RibbonG4Tough = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4ToughGreat), x => x.RibbonG4ToughGreat, (x, v) => x.RibbonG4ToughGreat = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4ToughUltra), x => x.RibbonG4ToughUltra, (x, v) => x.RibbonG4ToughUltra = v);
		Add<IRibbonSetUnique4>("第4世代", nameof(IRibbonSetUnique4.RibbonG4ToughMaster), x => x.RibbonG4ToughMaster, (x, v) => x.RibbonG4ToughMaster = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonChampionKalos), x => x.RibbonChampionKalos, (x, v) => x.RibbonChampionKalos = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonChampionG6Hoenn), x => x.RibbonChampionG6Hoenn, (x, v) => x.RibbonChampionG6Hoenn = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonBestFriends), x => x.RibbonBestFriends, (x, v) => x.RibbonBestFriends = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonTraining), x => x.RibbonTraining, (x, v) => x.RibbonTraining = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonBattlerSkillful), x => x.RibbonBattlerSkillful, (x, v) => x.RibbonBattlerSkillful = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonBattlerExpert), x => x.RibbonBattlerExpert, (x, v) => x.RibbonBattlerExpert = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonContestStar), x => x.RibbonContestStar, (x, v) => x.RibbonContestStar = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonMasterCoolness), x => x.RibbonMasterCoolness, (x, v) => x.RibbonMasterCoolness = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonMasterBeauty), x => x.RibbonMasterBeauty, (x, v) => x.RibbonMasterBeauty = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonMasterCuteness), x => x.RibbonMasterCuteness, (x, v) => x.RibbonMasterCuteness = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonMasterCleverness), x => x.RibbonMasterCleverness, (x, v) => x.RibbonMasterCleverness = v);
		Add<IRibbonSetCommon6>("第6世代", nameof(IRibbonSetCommon6.RibbonMasterToughness), x => x.RibbonMasterToughness, (x, v) => x.RibbonMasterToughness = v);
		AddCount<IRibbonSetMemory6>("第6世代", nameof(IRibbonSetMemory6.RibbonCountMemoryContest), x => x.RibbonCountMemoryContest, (x, v) => x.RibbonCountMemoryContest = v, 40);
		AddCount<IRibbonSetMemory6>("第6世代", nameof(IRibbonSetMemory6.RibbonCountMemoryBattle), x => x.RibbonCountMemoryBattle, (x, v) => x.RibbonCountMemoryBattle = v, 8);
		Add<IRibbonSetCommon7>("第7世代", nameof(IRibbonSetCommon7.RibbonChampionAlola), x => x.RibbonChampionAlola, (x, v) => x.RibbonChampionAlola = v);
		Add<IRibbonSetCommon7>("第7世代", nameof(IRibbonSetCommon7.RibbonBattleRoyale), x => x.RibbonBattleRoyale, (x, v) => x.RibbonBattleRoyale = v);
		Add<IRibbonSetCommon7>("第7世代", nameof(IRibbonSetCommon7.RibbonBattleTreeGreat), x => x.RibbonBattleTreeGreat, (x, v) => x.RibbonBattleTreeGreat = v);
		Add<IRibbonSetCommon7>("第7世代", nameof(IRibbonSetCommon7.RibbonBattleTreeMaster), x => x.RibbonBattleTreeMaster, (x, v) => x.RibbonBattleTreeMaster = v);
		Add<IRibbonSetCommon8>("第8世代", nameof(IRibbonSetCommon8.RibbonChampionGalar), x => x.RibbonChampionGalar, (x, v) => x.RibbonChampionGalar = v);
		Add<IRibbonSetCommon8>("第8世代", nameof(IRibbonSetCommon8.RibbonTowerMaster), x => x.RibbonTowerMaster, (x, v) => x.RibbonTowerMaster = v);
		Add<IRibbonSetCommon8>("第8世代", nameof(IRibbonSetCommon8.RibbonMasterRank), x => x.RibbonMasterRank, (x, v) => x.RibbonMasterRank = v);
		Add<IRibbonSetCommon8>("第8世代", nameof(IRibbonSetCommon8.RibbonTwinklingStar), x => x.RibbonTwinklingStar, (x, v) => x.RibbonTwinklingStar = v);
		Add<IRibbonSetCommon8>("第8世代", nameof(IRibbonSetCommon8.RibbonHisui), x => x.RibbonHisui, (x, v) => x.RibbonHisui = v);
		Add<IRibbonSetCommon9>("第9世代", nameof(IRibbonSetCommon9.RibbonChampionPaldea), x => x.RibbonChampionPaldea, (x, v) => x.RibbonChampionPaldea = v);
		Add<IRibbonSetCommon9>("第9世代", nameof(IRibbonSetCommon9.RibbonOnceInALifetime), x => x.RibbonOnceInALifetime, (x, v) => x.RibbonOnceInALifetime = v);
		Add<IRibbonSetCommon9>("第9世代", nameof(IRibbonSetCommon9.RibbonPartner), x => x.RibbonPartner, (x, v) => x.RibbonPartner = v);
		return list;
	}

	/// <summary>
	/// Which ribbons this Pokémon can legally carry, per PKHeX.Core's own
	/// RibbonVerifier: probe each ribbon on a clone (set it, ask the
	/// verifier whether that ribbon is flagged invalid). This accounts for
	/// origin generation, transfers and GO origin exactly like legality
	/// checking does. A second pass with all first-pass legal ribbons set
	/// resolves deadlock ribbons (e.g. Contest Star needs the five Master
	/// ribbons). Returns legal property names.
	/// </summary>
	public static HashSet<string> LegalRibbons(PKM pk, List<RibbonEntry> entries)
	{
		var legal = new HashSet<string>();
		try
		{
			var la = new LegalityAnalysis(pk);
			var enc = la.EncounterMatch;
			var history = la.Info.EvoChainsAllGens;
			bool Probe(RibbonEntry entry, Action<PKM>? alsoSet)
			{
				var clone = pk.Clone();
				alsoSet?.Invoke(clone);
				entry.Set(clone, true);
				var args = new RibbonVerifierArguments(clone, enc, history);
				Span<RibbonResult> results = stackalloc RibbonResult[RibbonVerifier.MaxRibbonCount];
				int count = RibbonVerifier.GetRibbonResults(args, results);
				// Gen3 contest counts report under the Gen4 property name
				// (RibbonCountG3Cool -> RibbonG3Cool) in RibbonResult.
				string alt = entry.Property.StartsWith("RibbonCountG3", StringComparison.Ordinal)
					? "RibbonG3" + entry.Property["RibbonCountG3".Length..]
					: entry.Property;
				for (int i = 0; i < count; i++)
				{
					if (!results[i].IsMissing
						&& (results[i].PropertyName == entry.Property
							|| results[i].PropertyName == alt))
						return false;
				}
				return true;
			}
			foreach (var entry in entries)
			{
				try { if (Probe(entry, null)) legal.Add(entry.Property); }
				catch { /* unprobeable = not vouched legal */ }
			}
			var firstPass = entries.Where(e => legal.Contains(e.Property)).ToList();
			foreach (var entry in entries)
			{
				if (legal.Contains(entry.Property))
					continue;
				try
				{
					if (Probe(entry, clone =>
					{
						foreach (var other in firstPass)
							other.Set(clone, true);
					}))
						legal.Add(entry.Property);
				}
				catch { }
			}
		}
		catch { /* unknown encounter: no ribbon can be vouched legal */ }
		return legal;
	}

	/// <summary>获得全部： set every legally-obtainable ribbon, clear illegal
	/// ones (marks untouched). Returns ribbons now set.</summary>
	public static int ApplyAllLegalRibbons(PKM pk)
	{
		var entries = RibbonEntries(pk);
		var legal = LegalRibbons(pk, entries);
		int set = 0;
		foreach (var entry in entries)
		{
			bool on = legal.Contains(entry.Property);
			entry.Set(pk, on);
			if (on)
				set++;
		}
		return set;
	}

	/// <summary>全部清除： remove every ribbon (marks untouched).</summary>
	public static void ClearAllRibbons(PKM pk)
	{
		foreach (var entry in RibbonEntries(pk))
			entry.Set(pk, false);
	}

	public static bool CanLearn(bool[] learnable, ushort move)
		=> move < learnable.Length && learnable[move];

	// ---- Z-A 甜甜圈 (desktop-style editor support) ----

	/// <summary>五味顺序（与 DonutInfo.RecalculateDonutFlavors 一致）：辣/涩/甜/苦/酸。</summary>
	public static readonly string[] DonutTasteNames = ["辣", "涩", "甜", "苦", "酸"];

	/// <summary>Five-flavor profile of a donut from its 8 berries.</summary>
	public static int[] DonutFlavorProfile(Donut9a donut)
	{
		var flavors = new int[5];
		try { donut.RecalculateDonutFlavors(flavors); }
		catch { /* unknown berries contribute 0 */ }
		return flavors;
	}

	public static bool DonutIsOccupied(Donut9a donut) => donut.MillisecondsSince1970 != 0;

	public static string DonutSummary(Donut9a donut)
	{
		if (!DonutIsOccupied(donut))
			return "空位";
		var flavors = new[] { donut.Flavor0, donut.Flavor1, donut.Flavor2 }
			.Where(f => f != 0)
			.Select(f => DonutFlavorName(DonutFlavorIndex(f)));
		return $"{donut.Stars} 星 · 饱腹 {donut.Calories} 千卡 · 等级提升 +{donut.LevelBoost}"
			+ $" · {string.Join(" / ", flavors)}";
	}

	/// <summary>Raw 0x48-byte donut record (desktop import/export unit).</summary>
	public static byte[] DonutToBytes(Donut9a donut) => donut.Data.ToArray();

	/// <summary>
	/// Import one raw donut record. Accepts exactly Donut9a.Size bytes, or
	/// a longer file whose first record is used by the caller slicing.
	/// Returns false (no write) on a bad length.
	/// </summary>
	public static bool TryImportDonut(Donut9a target, ReadOnlySpan<byte> data)
	{
		if (data.Length < Donut9a.Size)
			return false;
		data[..Donut9a.Size].CopyTo(target.Data);
		if (target.MillisecondsSince1970 == 0)
		{
			// A zero timestamp reads as empty in-game even with data.
			var now = DateTime.Now;
			target.MillisecondsSince1970 = (ulong)(now - Donut9a.Epoch).TotalMilliseconds;
			try { target.DateTime1900.Timestamp = now; } catch { }
		}
		try { target.RecalculateDonutStats(); } catch { }
		return true;
	}

	/// <summary>Copy one donut over a range [start, endExclusive). Returns slots written.</summary>
	public static int CloneDonutToRange(SAV9ZA sav, int source, int start, int endExclusive)
	{
		int written = 0;
		var src = sav.Donuts.GetDonut(Math.Clamp(source, 0, DonutPocket9a.MaxCount - 1));
		var bytes = DonutToBytes(src);
		for (int i = Math.Clamp(start, 0, DonutPocket9a.MaxCount);
			i < Math.Clamp(endExclusive, 0, DonutPocket9a.MaxCount); i++)
		{
			if (i == source)
				continue;
			bytes.CopyTo(sav.Donuts.GetDonut(i).Data);
			written++;
		}
		return written;
	}

	// ---- 图鉴编辑 (real writes to the save's dex flags) ----

	/// <summary>Dex state of one species in the loaded save.</summary>
	public sealed record DexState(bool Seen, bool Caught, bool ShinySeen,
		bool SupportsShiny, bool SupportsGenderFormLanguage, string Note,
		bool AlphaSeen = false, bool SupportsAlpha = false, bool HasStorage = true);

	private static bool DexShinySeen(SaveFile sav, ushort species)
	{
		try
		{
			switch (sav)
			{
				case SAV9ZA za:
					var entry = za.Zukan.GetEntry(species);
					for (byte f = 0; f < 32; f++)
						if (entry.GetIsShinySeen(f))
							return true;
					return false;
				case SAV9SV sv:
					return sv.Zukan.DexPaldea.Get(species).GetSeenIsShiny()
						|| sv.Zukan.DexKitakami.Get(species).GetIsModelSeen(true);
				case SAV8BS bs:
					bs.Zukan.GetGenderFlags(species, out _, out _, out bool ms, out bool fs);
					return ms || fs;
				case SAV8LA la:
					return la.PokedexSave.GetSelectedShiny(species);
				default:
					// Gen5-8 Zukan<T>: seen bit regions 2/3 = shiny male/female.
					if (TryGetZukan(sav, out var apply))
						return apply(species);
					return false;
			}
		}
		catch { return false; }
	}

	// Shiny-seen probe for the generic Zukan<T> generations (5/6/7/7b/8),
	// whose concrete types differ per save class.
	private static bool TryGetZukan(SaveFile sav, out Func<ushort, bool> shinySeen)
	{
		shinySeen = _ => false;
		switch (sav)
		{
			case SAV5 s: shinySeen = sp => s.Zukan.GetSeen(sp, 2) || s.Zukan.GetSeen(sp, 3); return true;
			case SAV6XY s: shinySeen = sp => s.Zukan.GetSeen(sp, 2) || s.Zukan.GetSeen(sp, 3); return true;
			case SAV6AO s: shinySeen = sp => s.Zukan.GetSeen(sp, 2) || s.Zukan.GetSeen(sp, 3); return true;
			case SAV7 s: shinySeen = sp => s.Zukan.GetSeen(sp, 2) || s.Zukan.GetSeen(sp, 3); return true;
			case SAV7b s: shinySeen = sp => s.Zukan.GetSeen(sp, 2) || s.Zukan.GetSeen(sp, 3); return true;
			case SAV8SWSH s: shinySeen = sp => s.Zukan.GetSeenRegion(sp, 0, 2) || s.Zukan.GetSeenRegion(sp, 0, 3) || s.Zukan.GetDisplayShiny(sp); return true;
			default: return false;
		}
	}

	/// <summary>False for 其他 species in every generation: in the
	/// game (HOME / previous-generation transfers) but in no base or
	/// DLC regional dex section, so this game's dex does not record
	/// them and they are read-only — never written, whatever the
	/// underlying national-dex bytes would allow. Their display
	/// state is derived from owned Pokémon instead (see
	/// GetDexState). UI must say 本作图鉴不收录 and keep the row
	/// read-only instead of pretending a write happened.</summary>
	public static bool DexHasStorage(SaveFile sav, ushort species)
		=> RegionalDexSpecies(sav).Contains(species);

	private static readonly Dictionary<GameVersion, HashSet<ushort>> RegionalDexCache = new();

	/// <summary>Species in a base/DLC regional dex section (every
	/// section except 其他/全国; 全国 only when the game has no
	/// regional section at all). Cached per game version.</summary>
	private static HashSet<ushort> RegionalDexSpecies(SaveFile sav)
	{
		lock (RegionalDexCache)
		{
			if (RegionalDexCache.TryGetValue(sav.Version, out var cached))
				return cached;
		}
		var sections = DexSections(sav);
		var regional = sections.Where(sec => sec.Name is not ("其他" or "全国")).ToList();
		var source = regional.Count > 0 ? regional : sections;
		var set = new HashSet<ushort>(
			source.SelectMany(sec => sec.Entries).Select(e => e.Species));
		lock (RegionalDexCache)
			RegionalDexCache[sav.Version] = set;
		return set;
	}

	// ---- 其他 derived display (owned scan, never written) ----
	// 其他 rows show seen+caught when the species is owned (party or
	// boxes), plus shiny/alpha when an owned one is shiny/alpha.
	// Nothing is written to the save's dex. The display can be
	// cleared (clear section / clear all / clear selected); the
	// next import (a new save instance) rescans owned Pokémon and
	// derives it again.
	private static SaveFile? _derivedSav;
	private static Dictionary<ushort, (bool Shiny, bool Alpha)> _derivedOwned = new();
	private static readonly HashSet<ushort> _derivedCleared = new();

	private static void EnsureDerivedDexDisplay(SaveFile sav)
	{
		if (ReferenceEquals(_derivedSav, sav))
			return;
		_derivedSav = sav;
		_derivedCleared.Clear();
		_derivedOwned = new Dictionary<ushort, (bool, bool)>();
		void Scan(PKM? pk)
		{
			if (pk is null || pk.Species == 0 || pk.IsEgg)
				return;
			bool shiny = pk.IsShiny;
			bool alpha = pk is IAlphaReadOnly { IsAlpha: true }
				|| pk is IRibbonSetMark9 { RibbonMarkAlpha: true };
			if (_derivedOwned.TryGetValue(pk.Species, out var cur))
				_derivedOwned[pk.Species] = (cur.Shiny || shiny, cur.Alpha || alpha);
			else
				_derivedOwned[pk.Species] = (shiny, alpha);
		}
		try
		{
			for (int i = 0; i < Math.Clamp(sav.PartyCount, 0, 6); i++)
				try { Scan(sav.GetPartySlotAtIndex(i)); } catch { }
			for (int box = 0; box < sav.BoxCount; box++)
				for (int slot = 0; slot < sav.BoxSlotCount; slot++)
					try { Scan(sav.GetBoxSlotAtIndex(box, slot)); } catch { }
		}
		catch { /* derived display only; empty map = nothing owned */ }
	}

	/// <summary>Clear the derived 其他 display for these species
	/// (in-memory only; next import rescans owned and re-derives).</summary>
	private static void ClearDerivedDexDisplay(SaveFile sav, IEnumerable<ushort> species)
	{
		EnsureDerivedDexDisplay(sav);
		foreach (var sp in species)
			_derivedCleared.Add(sp);
	}

	// Regional-form (species, form) pairs that get their own dex row,
	// independent from the normal form (普通穿山鼠 vs 阿罗拉穿山鼠).
	// Only rows whose form is present in the loaded game are emitted.
	private static readonly (ushort Species, byte Form)[] RegionalDexForms =
	[
		// 阿罗拉
		(19,1),(20,1),(26,1),(27,1),(28,1),(37,1),(38,1),(50,1),(51,1),
		(52,1),(53,1),(74,1),(75,1),(76,1),(88,1),(89,1),(103,1),(105,1),
		// 伽勒尔 (喵喵 f2, 呆壳兽 f2, 达摩狒狒 f2/f3)
		(52,2),(77,1),(78,1),(79,1),(80,2),(83,1),(110,1),(122,1),
		(144,1),(145,1),(146,1),(199,1),(222,1),(263,1),(264,1),
		(554,1),(555,2),(555,3),(562,1),(618,1),
		// 洗翠
		(58,1),(59,1),(100,1),(101,1),(157,1),(211,1),(215,1),(503,1),
		(549,1),(570,1),(571,1),(628,1),(705,1),(706,1),(713,1),(724,1),
		// 帕底亚 (肯泰罗三形态, 乌波)
		(128,1),(128,2),(128,3),(194,1),
	];

	private static bool IsRegionalDexForm(ushort species, byte form)
		=> RegionalDexForms.Contains((species, form));

	/// <summary>No form rows: dex sections list one row per species,
	/// counted by the in-game dex (帕底亚 400, 伽勒尔 400, 洗翠 242),
	/// not inflated by regional/Unown form rows. The entry's Form is
	/// only the native form used for the sprite (e.g. PLA 洗翠卡蒂狗);
	/// state is species-level.</summary>
	public static List<byte> DexRowForms(SaveFile sav, ushort species) => [];

	/// <summary>Species rows only (no form expansion).</summary>
	private static List<DexEntry> ExpandDexForms(SaveFile sav, List<DexEntry> entries)
		=> entries.GroupBy(e => e.Species).Select(g => g.First()).ToList();

	public static DexState GetDexState(SaveFile sav, ushort species, byte form = 0)
	{
		bool seen = false, caught = false;
		try { seen = sav.GetSeen(species); } catch { }
		try { caught = sav.GetCaught(species); } catch { }
		bool shiny = DexShinySeen(sav, species);
		bool alpha = false;
		bool supportsAlpha = sav is SAV8LA or SAV9ZA;
		bool formRow = DexRowForms(sav, species).Contains(form);
		try
		{
			switch (sav)
			{
				case SAV9ZA za:
				{
					var e = za.Zukan.GetEntry(species);
					alpha = e.GetIsSeenAlpha();
					if (formRow)
					{
						seen = e.GetIsFormSeen(form);
						caught = e.GetIsFormCaught(form);
						shiny = e.GetIsShinySeen(form);
					}
					break;
				}
				case SAV9SV sv:
					if (formRow)
					{
						var e = sv.Zukan.DexKitakami.Get(species);
						seen = e.GetSeenForm(form);
						caught = e.GetObtainedForm(form);
					}
					break;
				case SAV8LA la:
				{
					byte f = form;
					if (!la.PokedexSave.HasFormStorage(species, f))
					{
						// e.g. 洗翠形态 only: fall back to stored form.
						for (byte i = 0; i < 4; i++)
							if (la.PokedexSave.HasFormStorage(species, i)) { f = i; break; }
					}
					if (la.PokedexSave.HasFormStorage(species, f))
					{
						byte seenFlags = la.PokedexSave.GetPokeSeenInWildFlags(species, f);
						byte obtainFlags = la.PokedexSave.GetPokeObtainFlags(species, f);
						byte caughtFlags = la.PokedexSave.GetPokeCaughtInWildFlags(species, f);
						if (formRow || true)
						{
							seen = (seenFlags & 0x03) != 0;
							caught = (obtainFlags & 0x03) != 0;
							shiny = ((seenFlags | obtainFlags | caughtFlags) & 0xF0) != 0
								|| la.PokedexSave.GetSelectedShiny(species);
						}
						alpha = ((seenFlags | obtainFlags | caughtFlags) & 0xCC) != 0;
					}
					break;
				}
				case SAV8SWSH sw:
					if (formRow && sw.Zukan.GetEntry(species, out _))
					{
						seen = sw.Zukan.GetSeenRegion(species, form, 0)
							|| sw.Zukan.GetSeenRegion(species, form, 1)
							|| sw.Zukan.GetSeenRegion(species, form, 2)
							|| sw.Zukan.GetSeenRegion(species, form, 3);
						shiny = sw.Zukan.GetSeenRegion(species, form, 2)
							|| sw.Zukan.GetSeenRegion(species, form, 3);
					}
					break;
				case SAV8BS bs:
					if (formRow && Zukan8b.GetFormCount(species) > form)
					{
						seen = bs.Zukan.GetHasFormFlag(species, form, false)
							|| bs.Zukan.GetHasFormFlag(species, form, true);
						shiny = bs.Zukan.GetHasFormFlag(species, form, true);
					}
					break;
				case SAV7 s7:
					if (formRow && DexFormCount7(s7, species) > form)
					{
						int idx = s7.Zukan.GetEntryIndex(species, form);
						seen = s7.Zukan.GetSeen((ushort)(idx + 1), 0)
							|| s7.Zukan.GetSeen((ushort)(idx + 1), 1)
							|| s7.Zukan.GetSeen((ushort)(idx + 1), 2)
							|| s7.Zukan.GetSeen((ushort)(idx + 1), 3);
						shiny = s7.Zukan.GetSeen((ushort)(idx + 1), 2)
							|| s7.Zukan.GetSeen((ushort)(idx + 1), 3);
					}
					break;
				case SAV7b s7b:
					if (formRow && DexFormUtil.GetDexFormCountGG(species) > form)
					{
						int idx = s7b.Zukan.GetEntryIndex(species, form);
						seen = s7b.Zukan.GetSeen((ushort)(idx + 1), 0)
							|| s7b.Zukan.GetSeen((ushort)(idx + 1), 1)
							|| s7b.Zukan.GetSeen((ushort)(idx + 1), 2)
							|| s7b.Zukan.GetSeen((ushort)(idx + 1), 3);
						shiny = s7b.Zukan.GetSeen((ushort)(idx + 1), 2)
							|| s7b.Zukan.GetSeen((ushort)(idx + 1), 3);
					}
					break;
				case SAV5 s5:
					if (formRow)
					{
						var (index, count) = s5.Zukan.GetFormIndex(species);
						if (count > form)
						{
							seen = s5.Zukan.GetFormSeen(index + form, false)
								|| s5.Zukan.GetFormSeen(index + form, true);
							shiny = s5.Zukan.GetFormSeen(index + form, true);
						}
					}
					break;
				case SAV6XY s6:
					if (formRow)
					{
						var (index, count) = s6.Zukan.GetFormIndex(species);
						if (count > form)
						{
							seen = s6.Zukan.GetFormSeen(index + form, false)
								|| s6.Zukan.GetFormSeen(index + form, true);
							shiny = s6.Zukan.GetFormSeen(index + form, true);
						}
					}
					break;
				case SAV6AO s6:
					if (formRow)
					{
						var (index, count) = s6.Zukan.GetFormIndex(species);
						if (count > form)
						{
							seen = s6.Zukan.GetFormSeen(index + form, false)
								|| s6.Zukan.GetFormSeen(index + form, true);
							shiny = s6.Zukan.GetFormSeen(index + form, true);
						}
					}
					break;
				case SAV4 s4:
					if (formRow)
						seen = s4.Dex.GetForms(species).Contains(form);
					break;
			}
		}
		catch { /* species-level state above still reported */ }
		bool shinySupport = sav.Generation >= 5;
		bool detailSupport = sav.Generation >= 4;
		string note = sav switch
		{
			SAV8LA => "阿尔宙斯图鉴为调查课题制：见过/捕获按获得标记写入，闪光为图鉴展示标记，头目见过单独标记。",
			SAV9ZA => "支持见过/捕获/闪光见过/头目见过，以及性别/形态/语言标记。",
			_ when sav.Generation <= 3 => "第1-3世代图鉴只有见过/捕获标记（无闪光/性别/形态/语言）。",
			_ when sav.Generation == 4 => "第4世代支持性别/形态/语言（部分种类），无闪光见过标记。",
			_ => "支持见过/捕获/闪光见过，以及性别/形态/语言标记。",
		};
		bool hasStorage = DexHasStorage(sav, species);
		if (!hasStorage)
		{
			// 其他 read-only: display derived from owned Pokémon
			// (seen+caught, shiny/alpha if an owned one is), unless
			// the display was cleared; never written to the save.
			EnsureDerivedDexDisplay(sav);
			bool owned = !_derivedCleared.Contains(species)
				&& _derivedOwned.TryGetValue(species, out var derived);
			seen = caught = owned;
			shiny = owned && _derivedOwned[species].Shiny;
			alpha = owned && _derivedOwned[species].Alpha;
			note = "本作图鉴不收录（只读）：按已拥有的宝可梦显示见过/捕获"
				+ "（拥有闪光/头目时显示闪光/头目），不写入存档；"
				+ "清空显示后，下次导入存档会重新扫描拥有的宝可梦。";
		}
		return new DexState(seen, caught, shinySupport && shiny,
			shinySupport, detailSupport, note,
			alpha, supportsAlpha, hasStorage);
	}

	private static int DexFormCount7(SAV7 sav, ushort species)
		=> sav is SAV7USUM
			? DexFormUtil.GetDexFormCountUSUM(species)
			: DexFormUtil.GetDexFormCountSM(species);

	// ---- 锁闪判定 (shiny availability) ----

	private static readonly Dictionary<(EntityContext, ushort), bool> ShinyAvailableCache = new();

	private static int DexContextRank(EntityContext context) => context switch
	{
		EntityContext.Gen1 => 10,
		EntityContext.Gen2 => 20,
		EntityContext.Gen3 => 30,
		EntityContext.Gen4 => 40,
		EntityContext.Gen5 => 50,
		EntityContext.Gen6 => 60,
		EntityContext.Gen7 => 70,
		EntityContext.Gen7b => 75,
		EntityContext.Gen8 => 80,
		EntityContext.Gen8b => 81,
		EntityContext.Gen8a => 82,
		EntityContext.Gen9 => 90,
		EntityContext.Gen9a => 95,
		_ => 0,
	};

	/// <summary>
	/// True when a shiny of this species has legitimately existed in
	/// this game or an earlier one (wild/static/egg encounter, mystery
	/// gift, or a shiny pre-evolution that evolves into it) — i.e. it
	/// could be seen in this dex directly or via transfer. Species
	/// shiny-locked everywhere up to this game (e.g. SV 厄诡椪/桃歹郎/
	/// 太乐巴戈斯/够赞狗, Z-A 胡帕/玛机雅娜/玛夏多) return false:
	/// one-click complete must not grant their shiny-seen flag and
	/// the manual 闪 toggle is disabled for them. Derived from the
	/// encounter/gift database, cached per context+species; the first
	/// call for a context also warms the gift database.
	/// </summary>
	public static bool DexShinyAvailable(SaveFile sav, ushort species)
	{
		var key = (sav.Context, species);
		lock (ShinyAvailableCache)
		{
			if (ShinyAvailableCache.TryGetValue(key, out bool cached))
				return cached;
		}
		bool available = ComputeDexShinyAvailable(sav, species);
		lock (ShinyAvailableCache)
			ShinyAvailableCache[key] = available;
		return available;
	}

	private static bool ComputeDexShinyAvailable(SaveFile sav, ushort species)
	{
		var candidates = new HashSet<ushort> { species };
		try
		{
			foreach (var (pre, _) in EvolutionTree.GetEvolutionTree(sav.Context)
				.Reverse.GetPreEvolutions(species, 0))
				candidates.Add(pre);
		}
		catch { /* no evolution tree for this context: species only */ }
		int rank = DexContextRank(sav.Context);
		foreach (ushort candidate in candidates)
		{
			try
			{
				var encounters = SearchEncounters([candidate],
					new DbFilters { IncludeGift = true, IncludeEgg = true }, 10000);
				if (encounters.Any(e => e.Shiny != Shiny.Never
					&& DexContextRank(e.Context) <= rank))
					return true;
			}
			catch { /* keep checking other candidates */ }
		}
		return false;
	}

	/// <summary>Cache-only shiny-availability probe for UI binds:
	/// false return = not computed yet (never blocks on a search).</summary>
	public static bool TryDexShinyAvailable(SaveFile sav, ushort species, out bool available)
	{
		lock (ShinyAvailableCache)
			return ShinyAvailableCache.TryGetValue((sav.Context, species), out available);
	}

	/// <summary>
	/// Warm the shiny-availability cache for every dex species off
	/// the UI thread (dex page open), so manual 闪 toggles and
	/// one-click complete never wait on encounter searches.
	/// </summary>
	public static Task PreloadDexShinyAvailability(SaveFile sav)
	{
		return Task.Run(() =>
		{
			try
			{
				foreach (ushort sp in DexSpecies(sav))
					DexShinyAvailable(sav, sp);
			}
			catch { /* cache warm-up only */ }
		});
	}

	/// <summary>
	/// Dispatch to the concrete dex block's bulk/entry APIs. Every branch
	/// writes into the save's own dex bytes (export SAV to persist).
	/// Returns false when this save has no writable dex API.
	/// </summary>
	private static bool DexApply(SaveFile sav, Action<DexOps> action)
	{
		DexOps? ops = sav switch
		{
			SAV4 s => new DexOps(s.Dex.CompleteDex, s.Dex.SeenAll, s.Dex.CaughtAll,
				(sp, shiny) => s.Dex.SetDexEntryAll(sp, shiny), s.Dex.ClearDexEntryAll,
				(sp, v, shiny) => s.Dex.SetAllSeen(v, shiny)),
			// Gen5/6 dex blocks are standalone (not ZukanBase): GiveAll
			// is their entry-all, SeenAll/CaughtAll the bulk APIs.
			SAV5 s => new DexOps(
				shiny => { s.Zukan.SeenAll(shiny); s.Zukan.CaughtAll(LanguageID.ChineseS, true); s.Zukan.IsNationalDexUnlocked = true; },
				shiny => s.Zukan.SeenAll(shiny),
				_ => s.Zukan.CaughtAll(LanguageID.ChineseS, true),
				(sp, shiny) => s.Zukan.GiveAll(sp, true, shiny, LanguageID.ChineseS, true),
				sp => { s.Zukan.ClearSeen(sp); s.Zukan.SetCaught(sp, false); s.Zukan.SetAllLanguage(sp, false); },
				(sp, v, shiny) => s.Zukan.GiveAll(sp, v, shiny, LanguageID.ChineseS, true)),
			SAV6XY s => Zukan6Ops(s.Zukan),
			SAV6AO s => Zukan6Ops(s.Zukan),
			SAV7 s => ZukanOps(s.Zukan),
			SAV7b s => ZukanOps(s.Zukan),
			SAV8SWSH s => ZukanOps(s.Zukan),
			SAV8BS s => ZukanOps(s.Zukan),
			SAV9SV s => ZukanOps(s.Zukan),
			SAV9ZA s => ZukanOps(s.Zukan),
			_ => null,
		};
		if (ops is null)
			return false;
		action(ops);
		return true;
	}

	private sealed record DexOps(
		Action<bool> Complete, Action<bool> SeenAll, Action<bool> CaughtAll,
		Action<ushort, bool> EntryAll, Action<ushort> ClearEntry,
		Action<ushort, bool, bool> SetAllSeenSpecies);

	private static DexOps Zukan6Ops(Zukan6 zukan) => new(
		shiny => { zukan.SeenAll(shiny); zukan.CaughtAll(LanguageID.ChineseS, true); zukan.IsNationalDexUnlocked = true; },
		shiny => zukan.SeenAll(shiny),
		_ => zukan.CaughtAll(LanguageID.ChineseS, true),
		(sp, shiny) => zukan.GiveAll(sp, true, shiny, LanguageID.ChineseS, true),
		sp => { zukan.ClearSeen(sp); zukan.SetCaught(sp, false); zukan.SetAllLanguage(sp, false); },
		(sp, v, shiny) => zukan.GiveAll(sp, v, shiny, LanguageID.ChineseS, true));

	private static DexOps ZukanOps<T>(ZukanBase<T> zukan) where T : SaveFile => new(
		shiny => zukan.CompleteDex(shiny),
		shiny => zukan.SeenAll(shiny),
		shiny => zukan.CaughtAll(shiny),
		(sp, shiny) => zukan.SetDexEntryAll(sp, shiny),
		sp => zukan.ClearDexEntryAll(sp),
		// Per-species seen toggle: entry-all/clear are the granular APIs
		// every generation exposes; seen-only is handled by caller logic.
		(sp, v, shiny) => { if (v) zukan.SetDexEntryAll(sp, shiny); else zukan.ClearDexEntryAll(sp); });

	/// <summary>Species that exist in this save's game (dex list).</summary>
	public static List<ushort> DexSpecies(SaveFile sav)
	{
		var list = new List<ushort>();
		for (ushort i = 1; i <= sav.MaxSpeciesID; i++)
		{
			bool inGame;
			try { inGame = sav.Personal.IsSpeciesInGame(i); }
			catch { inGame = true; }
			if (inGame)
				list.Add(i);
		}
		return list;
	}

	/// <summary>
	/// Dex completion for this save's own game dex: counts only the
	/// species in <see cref="DexSpecies"/> (e.g. Z-A's regional dex,
	/// not the full national list), via <see cref="GetDexState"/>.
	/// </summary>
	public static (int Seen, int Caught, int Total) DexCompletion(SaveFile sav)
	{
		var all = DexSpecies(sav);
		int seen = 0, caught = 0;
		foreach (var sp in all)
		{
			var st = GetDexState(sav, sp);
			if (st.Seen) seen++;
			if (st.Caught) caught++;
		}
		return (seen, caught, all.Count);
	}

	// ---- 图鉴分区 (regional / DLC dex sections) ----

	/// <summary>One dex entry: species + its number in this section
	/// (regional numbering; national number for 全国/其他 sections).</summary>
	public sealed record DexEntry(ushort Species, int Number, byte Form = 0);

	/// <summary>One dex section (tab): e.g. 帕底亚 / 北上乡 / 蓝莓学园,
	/// entries in regional-dex order.</summary>
	public sealed record DexSection(string Name, IReadOnlyList<DexEntry> Entries);

	private static List<DexEntry> DexEntriesFromTable(string table, int startNumber = 1)
	{
		var list = new List<DexEntry>();
		int number = startNumber;
		foreach (var part in table.Split(','))
			if (ushort.TryParse(part, out ushort sp) && sp > 0)
				list.Add(new DexEntry(sp, number++));
		return list;
	}

	private static List<DexEntry> NationalDexEntries(SaveFile sav, int maxSpecies = 0)
	{
		int max = maxSpecies > 0 ? maxSpecies : sav.MaxSpeciesID;
		var list = new List<DexEntry>(max);
		for (int i = 1; i <= max; i++)
			list.Add(new DexEntry((ushort)i, i));
		return list;
	}

	/// <summary>
	/// Build a section from PKHeX.Core personal data: every form entry
	/// carries the species' regional dex index (0 = not in this dex);
	/// only species present in the game count (Z-A's table also holds
	/// not-present species reusing dex indexes). Sorted by regional
	/// number, one entry per species.
	/// </summary>
	private static List<DexEntry> DexEntriesFromPersonal(SaveFile sav,
		Func<PersonalInfo, bool> present, Func<PersonalInfo, int> dexIndex)
	{
		// One entry per species at its regional number. Form is the
		// native form for the sprite only: normal form when it is in
		// this dex, else the regional form that is (PLA 洗翠形态,
		// SV 帕底亚乌波), else form 0. No extra form rows, so the
		// section count is the in-game dex count.
		var best = new Dictionary<ushort, (int Index, byte Form, int Priority)>();
		for (ushort sp = 1; sp <= sav.MaxSpeciesID; sp++)
		{
			int forms;
			try { forms = Math.Max(1, (int)sav.Personal[sp].FormCount); }
			catch { forms = 1; }
			for (byte form = 0; form < forms; form++)
			{
				PersonalInfo info;
				try { info = sav.Personal.GetFormEntry(sp, form); }
				catch { continue; }
				if (!present(info))
					continue;
				int index = dexIndex(info);
				if (index <= 0)
					continue;
				// PLA: the Hisuian form is the dex native (both forms
				// carry the Hisui index); elsewhere normal first.
				int priority = sav is SAV8LA
					? IsRegionalDexForm(sp, form) ? 0 : form == 0 ? 1 : 2
					: form == 0 ? 0 : IsRegionalDexForm(sp, form) ? 1 : 2;
				byte entryForm = priority == 2 ? (byte)0 : form;
				if (!best.TryGetValue(sp, out var cur) || priority < cur.Priority)
					best[sp] = (index, entryForm, priority);
			}
		}
		return best.Select(kv => new DexEntry(kv.Key, kv.Value.Index, kv.Value.Form))
			.OrderBy(e => e.Number).ToList();
	}

	/// <summary>Species in the game but in no regional/DLC dex section
	/// — HOME / previous-generation transfers (e.g. SV/SwSh legendaries
	/// with no dex entry, BDSP/older games' non-regional species) —
	/// in their own 其他 section, national order/numbering. Must be
	/// called before any 全国 section is added (全国 contains them).</summary>
	private static DexSection? OtherDexSection(SaveFile sav, List<DexSection> sections)
	{
		var inDex = new HashSet<ushort>(sections.SelectMany(s => s.Entries).Select(e => e.Species));
		var rest = DexSpecies(sav).Where(sp => !inDex.Contains(sp))
			.Select(sp => new DexEntry(sp, sp)).ToList();
		return rest.Count > 0 ? new DexSection("其他", rest) : null;
	}

	// Regional dex order tables for generations whose PKHeX.Core
	// personal data carries no dex index (Gen2-7). Species ids in
	// regional-dex order; numbering is the position (1-based).
	// 城都 (金/银/水晶, 251)
	private const string DexJohto =
		"152,153,154,155,156,157,158,159,160,16,17,18,21,22,163,164,19,20,161,162,172,25,26,10,11,12,13,14,15,165,166,167,168,74,75,76,41,42,169,173,35,36,174,39,40,175,176,27,28,23,24,206,179,180,181,194,195,92,93,94,201,95,208,69,70,71,187,188,189,46,47,60,61,62,186,129,130,118,119,79,80,199,43,44,45,182,96,97,63,64,65,132,204,205,29,30,31,32,33,34,193,191,192,102,103,185,202,48,49,123,212,127,214,109,110,88,89,81,82,100,101,190,209,210,37,38,58,59,234,183,184,50,51,56,57,52,53,54,55,66,67,68,236,106,107,237,203,128,241,240,126,238,124,239,125,122,235,83,177,178,211,72,73,98,99,213,120,121,90,91,222,223,224,170,171,86,87,108,114,133,134,135,136,196,197,116,117,230,207,225,220,221,216,217,231,232,226,227,84,85,77,78,104,105,115,111,112,198,228,229,218,219,215,200,137,233,113,242,131,138,139,140,141,142,143,1,2,3,4,5,6,7,8,9,144,145,146,243,244,245,147,148,149,246,247,248,249,250,150,151,251";
	// 城都 (心金/魂银, 256): Johto + Ambipom/Mismagius/Honchkrow/
	// Tangrowth/Yanmega after their pre-evolutions.
	private const string DexJohtoUpdated =
		"152,153,154,155,156,157,158,159,160,16,17,18,21,22,163,164,19,20,161,162,172,25,26,10,11,12,13,14,15,165,166,167,168,74,75,76,41,42,169,173,35,36,174,39,40,175,176,27,28,23,24,206,179,180,181,194,195,92,93,94,201,95,208,69,70,71,187,188,189,46,47,60,61,62,186,129,130,118,119,79,80,199,43,44,45,182,96,97,63,64,65,132,204,205,29,30,31,32,33,34,193,469,191,192,102,103,185,202,48,49,123,212,127,214,109,110,88,89,81,82,100,101,190,424,209,210,37,38,58,59,234,183,184,50,51,56,57,52,53,54,55,66,67,68,236,106,107,237,203,128,241,240,126,238,124,239,125,122,235,83,177,178,211,72,73,98,99,213,120,121,90,91,222,223,224,170,171,86,87,108,114,465,133,134,135,136,196,197,116,117,230,207,225,220,221,216,217,231,232,226,227,84,85,77,78,104,105,115,111,112,198,430,228,229,218,219,215,200,429,137,233,113,242,131,138,139,140,141,142,143,1,2,3,4,5,6,7,8,9,144,145,146,243,244,245,147,148,149,246,247,248,249,250,150,151,251";
	private const string DexHoenn =
		"252,253,254,255,256,257,258,259,260,261,262,263,264,265,266,267,268,269,270,271,272,273,274,275,276,277,278,279,280,281,282,283,284,285,286,287,288,289,63,64,65,290,291,292,293,294,295,296,297,118,119,129,130,298,183,184,74,75,76,299,300,301,41,42,169,72,73,302,303,304,305,306,66,67,68,307,308,309,310,311,312,81,82,100,101,313,314,43,44,45,182,84,85,315,316,317,318,319,320,321,322,323,218,219,324,88,89,109,110,325,326,27,28,327,227,328,329,330,331,332,333,334,335,336,337,338,339,340,341,342,343,344,345,346,347,348,174,39,40,349,350,351,120,121,352,353,354,355,356,357,358,359,37,38,172,25,26,54,55,360,202,177,178,203,231,232,127,214,111,112,361,362,363,364,365,366,367,368,369,222,170,171,370,116,117,230,371,372,373,374,375,376,377,378,379,380,381,382,383,384,385,386";
	private const string DexHoennUpdated =
		"252,253,254,255,256,257,258,259,260,261,262,263,264,265,266,267,268,269,270,271,272,273,274,275,276,277,278,279,280,281,282,475,283,284,285,286,287,288,289,63,64,65,290,291,292,293,294,295,296,297,118,119,129,130,298,183,184,74,75,76,299,476,300,301,41,42,169,72,73,302,303,304,305,306,66,67,68,307,308,309,310,311,312,81,82,462,100,101,313,314,43,44,45,182,84,85,406,315,407,316,317,318,319,320,321,322,323,218,219,324,88,89,109,110,325,326,27,28,327,227,328,329,330,331,332,333,334,335,336,337,338,339,340,341,342,343,344,345,346,347,348,174,39,40,349,350,351,120,121,352,353,354,355,356,477,357,433,358,359,37,38,172,25,26,54,55,360,202,177,178,203,231,232,127,214,111,112,464,361,362,478,363,364,365,366,367,368,369,222,170,171,370,116,117,230,371,372,373,374,375,376,377,378,379,380,381,382,383,384,385,386";
	private const string DexSinnoh =
		"387,388,389,390,391,392,393,394,395,396,397,398,399,400,401,402,403,404,405,63,64,65,129,130,406,315,407,41,42,169,74,75,76,95,208,408,409,410,411,66,67,68,54,55,412,413,414,265,266,267,268,269,415,416,417,418,419,420,421,422,423,214,190,424,425,426,427,428,92,93,94,200,429,198,430,431,432,118,119,339,340,433,358,434,435,307,308,436,437,77,78,438,185,439,122,440,113,242,173,35,36,441,172,25,26,163,164,442,443,444,445,446,143,201,447,448,194,195,278,279,203,449,450,298,183,184,451,452,453,454,455,223,224,456,457,72,73,349,350,458,226,459,460,215,461,480,481,482,483,484,490";
	private const string DexSinnohExtended =
		"387,388,389,390,391,392,393,394,395,396,397,398,399,400,401,402,403,404,405,63,64,65,129,130,406,315,407,41,42,169,74,75,76,95,208,408,409,410,411,66,67,68,54,55,412,413,414,265,266,267,268,269,415,416,417,418,419,420,421,422,423,214,190,424,425,426,427,428,92,93,94,200,429,198,430,431,432,118,119,339,340,433,358,434,435,307,308,436,437,77,78,438,185,439,122,440,113,242,173,35,36,441,172,25,26,163,164,442,443,444,445,446,143,201,447,448,194,195,278,279,203,449,450,298,183,184,451,452,453,454,455,223,224,456,457,72,73,349,350,458,226,459,460,215,461,480,481,482,483,484,490,479,207,472,299,476,280,281,282,475,108,463,133,134,135,136,196,197,470,471,333,334,175,176,468,228,229,81,82,462,114,465,193,469,357,111,112,464,355,356,477,137,233,474,123,212,239,125,466,240,126,467,220,221,473,361,362,478,359,487";
	private const string DexUnovaUpdated =
		"494,495,496,497,498,499,500,501,502,503,504,505,509,510,519,520,521,540,541,542,191,192,506,507,508,179,180,181,54,55,298,183,184,447,448,206,531,511,512,513,514,515,516,543,544,545,109,110,81,82,462,58,59,240,126,467,239,125,466,19,20,41,42,169,88,89,527,528,524,525,526,95,208,532,533,534,529,530,300,301,427,428,546,547,548,549,517,518,173,35,36,133,134,135,136,196,197,470,471,551,552,553,554,555,550,568,569,572,573,627,628,629,630,27,28,557,558,559,560,556,561,328,329,330,562,563,564,565,566,567,599,600,601,406,315,407,574,575,576,577,578,579,415,416,587,214,127,522,523,418,419,570,571,580,581,588,589,616,617,585,586,590,591,351,299,476,304,305,306,343,344,636,637,595,596,597,598,602,603,604,592,593,594,610,611,612,335,336,605,606,607,608,609,631,632,613,614,615,641,642,645,451,452,227,322,323,325,326,425,426,353,354,278,279,337,338,359,114,465,619,620,207,472,624,625,638,639,640,535,536,537,618,213,458,226,223,224,222,120,121,320,321,131,363,364,365,333,334,37,38,436,437,215,461,225,582,583,584,220,221,473,132,374,375,376,86,87,538,539,626,621,622,623,633,634,635,287,288,289,341,342,174,39,40,108,463,193,469,357,455,453,454,246,247,248,643,644,646,647,648,649";
	private const string DexKalosCentral =
		"650,651,652,653,654,655,656,657,658,659,660,263,264,661,662,663,16,17,18,664,665,666,10,11,12,13,14,15,511,512,513,514,515,516,172,25,26,399,400,206,298,183,184,412,413,414,283,284,129,130,341,342,118,119,318,319,667,668,54,55,83,447,448,280,281,282,475,669,670,671,406,315,407,165,166,415,416,300,301,1,2,3,4,5,6,7,8,9,672,673,674,675,676,84,85,311,312,316,317,559,560,63,64,65,43,44,45,182,161,162,290,291,292,677,678,352,679,680,681,543,544,545,531,235,453,454,580,581,682,683,684,685,313,314,187,188,189,446,143,293,294,295,307,308,41,42,169,610,611,612,719,720,721";
	private const string DexKalosCoastal =
		"425,426,619,620,335,336,325,326,359,686,687,337,338,371,372,373,278,279,276,277,688,689,557,558,72,73,320,321,370,690,691,692,693,120,121,90,91,211,116,117,230,369,551,552,553,694,695,449,450,111,112,464,95,208,527,528,66,67,68,104,105,115,303,696,697,698,699,142,597,598,209,210,309,310,228,229,133,134,135,136,196,197,470,471,700,587,193,469,701,561,622,623,299,476,296,297,538,539,396,397,398,434,435,29,30,31,32,33,34,702,433,358,439,122,577,578,579,360,202,524,525,526,302,703,128,241,179,180,181,127,214,417,79,80,199,102,103,441,458,226,366,367,368,223,224,222,170,171,594,131,144,145,146";
	private const string DexKalosMountain =
		"50,51,328,329,330,443,444,445,74,75,76,218,219,213,451,452,194,195,704,705,706,588,589,616,617,69,70,71,455,92,93,94,60,61,62,186,23,24,618,339,340,509,510,261,262,504,505,624,625,707,198,430,590,591,270,271,272,418,419,550,708,709,710,711,607,608,609,479,81,82,462,100,101,568,569,220,221,473,712,713,613,614,238,124,582,583,584,459,460,225,215,461,532,533,534,324,27,28,304,305,306,246,247,248,631,632,167,168,21,22,615,227,714,715,207,472,163,164,174,39,40,353,354,570,571,574,575,576,438,185,327,216,217,108,463,123,212,132,333,334,621,633,634,635,147,148,149,716,717,718,150";
	private const string DexAlola =
		"722,723,724,725,726,727,728,729,730,731,732,733,734,735,19,20,10,11,12,165,166,167,168,172,25,26,736,737,738,438,185,440,113,242,446,143,79,80,199,278,279,63,64,65,52,53,81,82,462,88,89,58,59,96,97,296,297,235,739,740,92,93,94,425,426,200,429,41,42,169,50,51,21,22,627,628,629,630,56,57,225,741,742,743,548,549,546,547,54,55,129,130,339,340,66,67,68,524,525,526,703,302,744,745,327,72,73,456,457,746,370,222,747,748,90,91,371,372,373,506,507,508,133,134,135,136,196,197,470,471,700,749,750,174,39,40,128,241,283,284,751,752,753,754,755,756,46,47,60,61,62,186,118,119,349,350,594,661,662,663,757,758,104,105,115,240,126,467,759,760,761,762,763,764,127,765,766,704,705,706,351,767,768,120,121,769,770,408,409,410,411,566,567,564,565,708,709,299,476,771,170,171,772,773,718,568,569,227,132,173,35,36,774,374,375,376,137,233,474,674,675,775,324,776,777,239,125,466,74,75,76,551,552,553,328,329,330,443,444,445,707,778,779,780,359,361,362,478,215,461,27,28,37,38,582,583,584,209,210,422,423,369,781,318,319,320,321,131,102,103,782,783,784,587,123,212,198,430,447,448,147,148,149,142,785,786,787,788,789,790,791,792,793,794,795,796,797,798,799,800,801,802";
	private const string DexAlolaUpdated =
		"722,723,724,725,726,727,728,729,730,731,732,733,734,735,19,20,10,11,12,165,166,167,168,427,428,686,687,570,571,676,172,25,26,736,737,738,438,185,440,113,242,446,143,79,80,199,278,279,63,64,65,52,53,81,82,462,88,89,439,122,23,24,206,58,59,96,97,296,297,235,739,740,92,93,94,425,426,198,430,41,42,169,714,715,50,51,21,22,627,628,629,630,56,57,225,701,741,742,743,669,670,671,548,549,546,547,54,55,238,124,129,130,339,340,86,87,66,67,68,524,525,526,703,302,303,744,745,327,72,73,456,457,746,370,222,747,748,90,91,366,367,368,223,224,458,226,371,372,373,506,507,508,133,134,135,136,196,197,470,471,700,179,180,181,749,750,174,39,40,128,241,283,284,751,752,753,754,755,756,46,47,60,61,62,186,118,119,550,349,350,594,661,662,663,757,758,104,105,115,240,126,467,636,637,759,760,761,762,763,764,127,163,164,352,765,766,704,705,706,351,767,768,120,121,769,770,138,139,140,141,345,346,347,348,408,409,410,411,566,567,564,565,696,697,698,699,246,247,248,708,709,177,178,299,476,771,170,171,772,773,803,804,718,568,569,572,573,204,205,227,132,173,35,36,605,606,774,374,375,376,137,233,474,674,675,775,324,776,228,229,702,777,309,310,239,125,466,74,75,76,551,552,553,328,329,330,443,444,445,343,344,622,623,707,778,353,354,592,593,779,780,359,361,362,478,215,461,27,28,37,38,582,583,584,559,560,624,625,209,210,422,423,369,781,318,319,690,691,692,693,320,321,131,357,102,103,341,342,619,620,782,783,784,587,123,212,214,190,424,667,668,200,429,621,108,463,447,448,147,148,149,142,785,786,787,788,789,790,791,792,793,805,806,794,795,796,797,798,799,800,801,802,807";

	/// <summary>
	/// Dex sections (tabs) for this save's game, in game order:
	/// base regional dex first, then DLC dexes, then 其他 (species in
	/// the game but in no regional/DLC dex — HOME / previous-gen
	/// transfers — national order), then 全国 where the game has one.
	/// Games whose regional dex already covers every in-game species
	/// (Z-A, PLA, LGPE, Gen1/2) get no 其他 section. Switch games
	/// read the regional numbering straight from PKHeX.Core personal
	/// data; older games use the regional order tables above.
	/// </summary>
	public static List<DexSection> DexSections(SaveFile sav)
	{
		var sections = new List<DexSection>();
		void Add(string name, List<DexEntry> entries, bool expand = true)
		{
			if (entries.Count > 0)
				sections.Add(new DexSection(name,
					expand ? ExpandDexForms(sav, entries) : entries));
		}
		void AddOther()
		{
			if (OtherDexSection(sav, sections) is { } other)
				sections.Add(other);
		}

		switch (sav)
		{
			case SAV9SV:
				Add("帕底亚", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo9SV)p).IsPresentInGame, p => ((PersonalInfo9SV)p).DexPaldea), expand: false);
				Add("北上乡", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo9SV)p).IsPresentInGame, p => ((PersonalInfo9SV)p).DexKitakami), expand: false);
				Add("蓝莓学园", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo9SV)p).IsPresentInGame, p => ((PersonalInfo9SV)p).DexBlueberry), expand: false);
				AddOther();
				break;
			case SAV9ZA:
				// DexIndex 1-232 = 密阿雷图鉴, 233-364 = 异次元图鉴
				// (numbered 1-132 in-game).
				Add("密阿雷", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo9ZA)p).IsPresentInGame && ((PersonalInfo9ZA)p).IsLumioseNative,
					p => ((PersonalInfo9ZA)p).DexIndex), expand: false);
				Add("异次元", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo9ZA)p).IsPresentInGame && ((PersonalInfo9ZA)p).IsHyperspaceNative,
					p => ((PersonalInfo9ZA)p).DexIndex - 232), expand: false);
				AddOther();
				break;
			case SAV8SWSH:
				Add("伽勒尔", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8SWSH)p).IsPresentInGame, p => ((PersonalInfo8SWSH)p).PokeDexIndex), expand: false);
				Add("铠之孤岛", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8SWSH)p).IsPresentInGame, p => ((PersonalInfo8SWSH)p).ArmorDexIndex), expand: false);
				Add("王冠雪原", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8SWSH)p).IsPresentInGame, p => ((PersonalInfo8SWSH)p).CrownDexIndex), expand: false);
				AddOther();
				break;
			case SAV8LA:
				// 洗翠 total + five local dexes (Local1-5 values are
				// the Hisui number itself, so rows keep 洗翠编号).
				Add("洗翠", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8LA)p).IsPresentInGame, p => ((PersonalInfo8LA)p).DexIndexHisui), expand: false);
				Add("黑曜原野", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8LA)p).IsPresentInGame, p => ((PersonalInfo8LA)p).DexIndexLocal1), expand: false);
				Add("红莲湿地", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8LA)p).IsPresentInGame, p => ((PersonalInfo8LA)p).DexIndexLocal2), expand: false);
				Add("群青海岸", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8LA)p).IsPresentInGame, p => ((PersonalInfo8LA)p).DexIndexLocal3), expand: false);
				Add("天冠山麓", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8LA)p).IsPresentInGame, p => ((PersonalInfo8LA)p).DexIndexLocal4), expand: false);
				Add("纯白冻土", DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8LA)p).IsPresentInGame, p => ((PersonalInfo8LA)p).DexIndexLocal5), expand: false);
				break;
			case SAV8BS:
				// 神奥图鉴 151: personal index stops at 150 (帕路奇亚);
				// 玛纳霏 is No.151 in-game with index 0 in the table.
				var sinnoh = DexEntriesFromPersonal(sav,
					p => ((PersonalInfo8BDSP)p).IsPresentInGame, p => ((PersonalInfo8BDSP)p).PokeDexIndex);
				sinnoh.Add(new DexEntry(490, 151));
				Add("神奥", sinnoh, expand: false);
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV7b:
				// 关都图鉴 153: 1-151 + 美录坦/美录梅塔.
				var kanto = NationalDexEntries(sav, 151);
				kanto.Add(new DexEntry(808, 152));
				kanto.Add(new DexEntry(809, 153));
				Add("关都", kanto);
				break;
			case SAV7USUM:
				Add("阿罗拉", DexEntriesFromTable(DexAlolaUpdated));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV7SM:
				Add("阿罗拉", DexEntriesFromTable(DexAlola));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV6XY:
				Add("卡洛斯中央", DexEntriesFromTable(DexKalosCentral));
				Add("卡洛斯海岸", DexEntriesFromTable(DexKalosCoastal));
				Add("卡洛斯山岳", DexEntriesFromTable(DexKalosMountain));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV6AO:
				Add("丰缘", DexEntriesFromTable(DexHoennUpdated));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV5B2W2:
				Add("合众", DexEntriesFromTable(DexUnovaUpdated, startNumber: 0));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV5BW:
				// 合众图鉴 156 = 全国 494-649 in order, numbered
				// 0-155 (比克提尼 is No.000).
				Add("合众", Enumerable.Range(494, 156)
					.Select((sp, i) => new DexEntry((ushort)sp, i)).ToList());
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV4HGSS:
				Add("城都", DexEntriesFromTable(DexJohtoUpdated));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV4Pt:
				Add("神奥", DexEntriesFromTable(DexSinnohExtended));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV4DP:
				Add("神奥", DexEntriesFromTable(DexSinnoh));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV3FRLG:
				Add("关都", NationalDexEntries(sav, 151));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV3RS or SAV3E:
				Add("丰缘", DexEntriesFromTable(DexHoenn));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV2:
				Add("城都", DexEntriesFromTable(DexJohto));
				AddOther();
				Add("全国", NationalDexEntries(sav));
				break;
			case SAV1:
				Add("关都", NationalDexEntries(sav, 151));
				break;
			default:
				Add("全国", DexSpecies(sav).Select(sp => new DexEntry(sp, sp)).ToList());
				break;
		}
		if (sections.Count == 0)
			Add("全国", DexSpecies(sav).Select(sp => new DexEntry(sp, sp)).ToList());
		return sections;
	}

	/// <summary>Per-section completion counts (seen/caught/shiny/total).</summary>
	public static (int Seen, int Caught, int Shiny, int Total) DexSectionCompletion(
		SaveFile sav, DexSection section)
	{
		int seen = 0, caught = 0, shiny = 0;
		foreach (var entry in section.Entries)
		{
			var st = GetDexState(sav, entry.Species, entry.Form);
			if (st.Seen) seen++;
			if (st.Caught) caught++;
			if (st.ShinySeen) shiny++;
		}
		return (seen, caught, shiny, section.Entries.Count);
	}

	/// <summary>
	/// 一键完成本图鉴： write seen+caught (+gender/form/language, and
	/// shiny-seen when requested) for every species in this section
	/// only. Species shared with other sections count there too (the
	/// save stores one flag set per species). Returns a read-back
	/// summary for the section.
	/// </summary>
	public static string CompleteDexSection(SaveFile sav, DexSection section, bool shinyToo)
	{
		if (!sav.HasPokeDex)
			return "此版本没有图鉴数据。";
		int noStorage = section.Entries.Count(e => !DexHasStorage(sav, e.Species));
		try
		{
			foreach (var entry in section.Entries)
			{
				if (!DexHasStorage(sav, entry.Species))
					continue;
				bool shinyHere = shinyToo && DexShinyAvailable(sav, entry.Species);
				// 锁闪 species never gain shiny-seen from one-click.
				// 一键完成含见/捕/闪（开关）/头（PLA/Z-A）。
				SetDexFlags(sav, entry.Species, true, true, shinyHere,
					entry.Form, alpha: sav is SAV8LA or SAV9ZA ? true : null);
			}
		}
		catch (Exception ex)
		{
			return $"完成{section.Name}图鉴失败：{ex.Message}";
		}
		var (seen, caught, shiny, total) = DexSectionCompletion(sav, section);
		int locked = shinyToo
			? section.Entries.Count(e => DexHasStorage(sav, e.Species)
				&& !DexShinyAvailable(sav, e.Species)) : 0;
		if (noStorage == total)
			return $"{section.Name}图鉴不收录这 {total} 种（只读，不写入）；"
				+ $"已拥有的按显示计：见 {seen}/{total} · 捕 {caught}/{total}"
				+ (shinyToo ? $" · 闪 {shiny}/{total}" : "") + "。";
		int alphaDone = section.Entries.Count(e =>
			GetDexState(sav, e.Species, e.Form).AlphaSeen);
		return $"{section.Name}完成：见 {seen}/{total} · 捕 {caught}/{total}"
			+ (shinyToo ? $" · 闪 {shiny}/{total}" : "")
			+ (sav is SAV8LA or SAV9ZA ? $" · 头 {alphaDone}/{total}" : "")
			+ (locked > 0 ? $"（{locked} 种锁闪未给闪光）" : "")
			+ (noStorage > 0 ? $"（{noStorage} 种本作图鉴不收录，未写入）" : "")
			+ "（已写入存档，导出 SAV 生效）";
	}

	/// <summary>
	/// Set seen/caught/shiny-seen/alpha for one species. Invariant:
	/// 捕/闪/头 each imply 见 (caught/shiny/alpha without seen is an
	/// impossible state); cancelling 见 clears 捕/闪/头 with it;
	/// otherwise toggles are independent (闪 does not imply 捕/头,
	/// 头 does not imply 捕/闪). Clearing all four clears the whole
	/// species entry (every form), never just the row's form.
	/// </summary>
	public static string SetDexFlags(SaveFile sav, ushort species,
		bool? seen, bool? caught, bool? shinySeen, byte form = 0, bool? alpha = null)
	{
		if (!sav.HasPokeDex)
			return "此版本没有图鉴数据。";
		if (!DexHasStorage(sav, species))
		{
			// Read-only 其他: setting is refused, but clearing
			// clears the derived display (re-derived on next import).
			if (seen == false)
			{
				ClearDerivedDexDisplay(sav, [species]);
				return $"{Species(species)}：已清空显示（本作图鉴不收录，只读；下次导入存档重新扫描拥有的宝可梦）。";
			}
			return $"{Species(species)}：本作图鉴不收录（只读，按已拥有的宝可梦显示），无法写入。";
		}
		var current = GetDexState(sav, species, form);
		bool wantSeen = seen ?? current.Seen;
		bool wantCaught = caught ?? current.Caught;
		bool wantShiny = shinySeen ?? current.ShinySeen;
		bool wantAlpha = alpha ?? current.AlphaSeen;
		// 锁闪 species cannot be manually marked shiny-seen either.
		bool shinyLocked = sav.Generation >= 5 && !DexShinyAvailable(sav, species);
		if (shinyLocked)
			wantShiny = false;
		// 取消见过连带取消捕/闪/头 (they cannot exist unseen),
		// unless explicitly set in the same call.
		if (seen == false)
		{
			if (caught != true) wantCaught = false;
			if (shinySeen != true) wantShiny = false;
			if (alpha != true) wantAlpha = false;
		}
		if (wantCaught || wantShiny || wantAlpha)
			wantSeen = true; // 捕/闪/头 => 见
		try
		{
			if (!wantSeen && !wantCaught && !wantShiny && !wantAlpha)
				ClearDexSpecies(sav, [species]); // 清除选中/清空: all forms, all states
			else if (sav is SAV8LA)
				SetDexFormFlags(sav, species, form, wantSeen, wantCaught, wantShiny, wantAlpha);
			else if (sav.Generation <= 3)
			{
				sav.SetSeen(species, wantSeen);
				sav.SetCaught(species, wantCaught);
			}
			else
			{
				// EntryAll writes seen+caught(+shiny, and ZA alpha);
				// then clear exactly the flags that should stay off,
				// so each toggle is independent of the others.
				DexApply(sav, ops => ops.EntryAll(species, wantShiny));
				if (!wantCaught)
					ClearDexCaughtOnly(sav, species);
				if (!wantShiny)
					ClearDexShinyOnly(sav, species);
				if (!wantSeen)
					ClearDexSeenOnly(sav, species);
				if (sav is SAV9ZA za)
					za.Zukan.GetEntry(species).SetIsSeenAlpha(wantAlpha);
			}
		}
		catch (Exception ex)
		{
			return $"图鉴写入失败：{ex.Message}";
		}
		var after = GetDexState(sav, species, form);
		string formLabel = form != 0
			? $"（{FormName(species, form, sav.Context)}）" : "";
		return $"{Species(species)}{formLabel}：见过 {(after.Seen ? "✓" : "✗")} · 捕获 {(after.Caught ? "✓" : "✗")}"
			+ (after.SupportsShiny ? $" · 闪光见过 {(after.ShinySeen ? "✓" : "✗")}" : "")
			+ (after.SupportsAlpha ? $" · 头目见过 {(after.AlphaSeen ? "✓" : "✗")}" : "")
			+ "（已写入存档，导出 SAV 生效）";
	}

	/// <summary>
	/// Write one form row independently (regional form / Unown form /
	/// alpha toggle). Caught is species-level in most generations
	/// (only SV/ZA/LA store per-form caught) and SV shiny is
	/// species-level; seen/shiny form flags are independent where
	/// the save stores them.
	/// </summary>
	private static void SetDexFormFlags(SaveFile sav, ushort species, byte form,
		bool wantSeen, bool wantCaught, bool wantShiny, bool wantAlpha)
	{
		switch (sav)
		{
			case SAV9ZA za:
			{
				var e = za.Zukan.GetEntry(species);
				e.SetIsFormSeen(form, wantSeen);
				e.SetIsFormCaught(form, wantCaught);
				e.SetIsShinySeen(form, wantShiny);
				e.SetIsSeenAlpha(wantAlpha);
				if (wantSeen)
				{
					e.SetIsGenderSeen(0, true);
					e.SetLanguageFlag((int)LanguageID.ChineseS, wantCaught);
				}
				break;
			}
			case SAV9SV sv:
			{
				var e = sv.Zukan.DexKitakami.Get(species);
				e.SetSeenForm(form, wantSeen);
				e.SetHeardForm(form, wantSeen);
				e.SetCheckedForm(form, wantSeen);
				e.SetObtainedForm(form, wantCaught);
				// SV shiny-seen is species-level (both blocks).
				e.SetIsModelSeen(true, wantShiny);
				sv.Zukan.DexPaldea.Get(species).SetSeenIsShiny(wantShiny);
				if (wantSeen)
				{
					e.SetIsGenderSeen(0, true);
					if (wantCaught)
						e.SetLanguageFlag((int)LanguageID.ChineseS, true);
				}
				// Mirror species state into Paldea block when this
				// form is the only/one of the seen forms.
				var paldea = sv.Zukan.DexPaldea.Get(species);
				paldea.SetIsFormSeen(form, wantSeen);
				break;
			}
			case SAV8LA la:
			{
				byte f = form;
				if (!la.PokedexSave.HasFormStorage(species, f))
					for (byte i = 0; i < 4; i++)
						if (la.PokedexSave.HasFormStorage(species, i)) { f = i; break; }
				if (la.PokedexSave.HasFormStorage(species, f))
				{
					byte bits = 0;
					if (wantSeen) bits |= 0x03;
					if (wantAlpha) bits |= 0x0C;
					if (wantShiny) bits |= 0x30;
					if (wantAlpha && wantShiny) bits |= 0xC0;
					la.PokedexSave.SetPokeSeenInWildFlags(species, f, bits);
					la.PokedexSave.SetPokeObtainFlags(species, f, (byte)(bits & (wantCaught ? 0xFF : 0xFC)));
					la.PokedexSave.SetPokeCaughtInWildFlags(species, f, (byte)(bits & (wantCaught ? 0xFF : 0xFC)));
				}
				// Selected shiny/alpha is part of the shiny read
				// (GetSelectedShiny): write it on every toggle, not
				// only when seen, or 闪 could never be turned off.
				try { la.PokedexSave.SetSelectedGenderForm(species, f, false, wantShiny, wantAlpha); } catch { }
				try
				{
					la.PokedexSave.SetResearchTaskProgressByForce(species,
						PokedexResearchTaskType8a.CatchAlpha, wantAlpha && wantCaught ? 1 : 0, 0);
				}
				catch { }
				if (wantSeen)
				{
					try { la.PokedexSave.SetPokeHasBeenUpdated(species); } catch { }
				}
				// Turning 闪/头/捕 off clears those bits on every
				// stored form, not just this row's form.
				if (!wantShiny || !wantAlpha || !wantCaught)
				{
					byte clearMask = (byte)((wantShiny ? 0 : 0xF0)
						| (wantAlpha ? 0 : 0xCC) | (wantCaught ? 0 : 0x03));
					for (byte i = 0; i < 4; i++)
					{
						if (i == f || !la.PokedexSave.HasFormStorage(species, i))
							continue;
						la.PokedexSave.SetPokeSeenInWildFlags(species, i,
							(byte)(la.PokedexSave.GetPokeSeenInWildFlags(species, i) & ~clearMask));
						la.PokedexSave.SetPokeObtainFlags(species, i,
							(byte)(la.PokedexSave.GetPokeObtainFlags(species, i) & ~clearMask));
						la.PokedexSave.SetPokeCaughtInWildFlags(species, i,
							(byte)(la.PokedexSave.GetPokeCaughtInWildFlags(species, i) & ~clearMask));
					}
				}
				break;
			}
			case SAV8SWSH sw:
			{
				for (int region = 0; region < 4; region++)
				{
					bool v = wantSeen && (region < 2 ? !wantShiny || true : wantShiny);
					// regions 0/1 normal seen, 2/3 shiny seen
					v = region < 2 ? wantSeen : wantShiny;
					sw.Zukan.SetSeenRegion(species, form, region, v);
				}
				sw.Zukan.SetCaught(species, wantCaught
					|| DexRowForms(sav, species).Any(other => other != form
						&& GetDexState(sav, species, other).Seen && sav.GetCaught(species)));
				if (wantSeen)
					sw.Zukan.SetFormDisplayed(species, form);
				break;
			}
			case SAV8BS bs:
			{
				if (Zukan8b.GetFormCount(species) > form)
				{
					bs.Zukan.SetHasFormFlag(species, form, false, wantSeen);
					bs.Zukan.SetHasFormFlag(species, form, true, wantShiny);
				}
				if (wantCaught)
					bs.Zukan.SetState(species, ZukanState8b.Caught);
				else if (wantSeen && bs.Zukan.GetState(species) < ZukanState8b.Seen)
					bs.Zukan.SetState(species, ZukanState8b.Seen);
				break;
			}
			case SAV7 s7:
			{
				if (DexFormCount7(s7, species) > form)
				{
					int idx = s7.Zukan.GetEntryIndex(species, form);
					for (int region = 0; region < 4; region++)
					{
						bool v = region < 2 ? wantSeen : wantShiny;
						s7.Zukan.SetSeen((ushort)(idx + 1), region, v);
						s7.Zukan.SetDisplayed(idx, region, v);
					}
				}
				// Species seen bit IS the form-0 bit in Gen7:
				// setting it for a regional form would mark the
				// normal form seen too.
				if (wantSeen && form == 0)
					s7.Zukan.SetSeen(species, true);
				s7.Zukan.SetCaught(species, wantCaught);
				break;
			}
			case SAV7b s7b:
			{
				if (DexFormUtil.GetDexFormCountGG(species) > form)
				{
					int idx = s7b.Zukan.GetEntryIndex(species, form);
					for (int region = 0; region < 4; region++)
					{
						bool v = region < 2 ? wantSeen : wantShiny;
						s7b.Zukan.SetSeen((ushort)(idx + 1), region, v);
						s7b.Zukan.SetDisplayed(idx, region, v);
					}
				}
				if (wantSeen && form == 0)
					s7b.Zukan.SetSeen(species, true);
				s7b.Zukan.SetCaught(species, wantCaught);
				break;
			}
			case SAV5 s5:
			{
				var (index, count) = s5.Zukan.GetFormIndex(species);
				if (count > form)
				{
					s5.Zukan.SetFormSeen(index + form, false, wantSeen);
					s5.Zukan.SetFormSeen(index + form, true, wantShiny);
				}
				if (wantSeen)
					s5.Zukan.SetSeen(species, 0, true);
				s5.Zukan.SetCaught(species, wantCaught);
				break;
			}
			case SAV6XY s6:
			{
				var (index, count) = s6.Zukan.GetFormIndex(species);
				if (count > form)
				{
					s6.Zukan.SetFormSeen(index + form, false, wantSeen);
					s6.Zukan.SetFormSeen(index + form, true, wantShiny);
				}
				if (wantSeen)
					s6.Zukan.SetSeen(species, 0, true);
				s6.Zukan.SetCaught(species, wantCaught);
				break;
			}
			case SAV6AO s6:
			{
				var (index, count) = s6.Zukan.GetFormIndex(species);
				if (count > form)
				{
					s6.Zukan.SetFormSeen(index + form, false, wantSeen);
					s6.Zukan.SetFormSeen(index + form, true, wantShiny);
				}
				if (wantSeen)
					s6.Zukan.SetSeen(species, 0, true);
				s6.Zukan.SetCaught(species, wantCaught);
				break;
			}
			case SAV4 s4:
			{
				var forms = s4.Dex.GetForms(species).Where(f => f != 0xFF).ToList();
				if (wantSeen && !forms.Contains(form))
					forms.Add(form);
				if (!wantSeen)
					forms.Remove(form);
				var span = new byte[Math.Max(forms.Count, 1)];
				for (int i = 0; i < span.Length; i++)
					span[i] = i < forms.Count ? forms[i] : (byte)0xFF;
				try { s4.Dex.SetForms(species, span); } catch { }
				s4.Dex.SetSeen(species, wantSeen || forms.Count > 0);
				s4.Dex.SetCaught(species, wantCaught);
				break;
			}
			default:
				// Gen1-3: no per-form storage.
				sav.SetSeen(species, wantSeen);
				sav.SetCaught(species, wantCaught);
				break;
		}
	}

	private static void ClearDexFormSeen((int Index, int Count) formIndex,
		Action<int, bool> setFormSeen, bool shinyOnly = false)
	{
		for (int i = 0; i < formIndex.Count; i++)
		{
			if (!shinyOnly)
				setFormSeen(formIndex.Index + i, false);
			setFormSeen(formIndex.Index + i, true);
		}
	}

	private static void ClearDexFormRegions7(SAV7 s, ushort species)
	{
		int count = DexFormCount7(s, species);
		for (byte f = 0; f < count; f++)
		{
			int idx = s.Zukan.GetEntryIndex(species, f);
			for (int region = 0; region < 4; region++)
			{
				s.Zukan.SetSeen((ushort)(idx + 1), region, false);
				s.Zukan.SetDisplayed(idx, region, false);
			}
		}
	}

	private static void ClearDexFormRegions7b(SAV7b s, ushort species)
	{
		int count = DexFormUtil.GetDexFormCountGG(species);
		for (byte f = 0; f < count; f++)
		{
			int idx = s.Zukan.GetEntryIndex(species, f);
			for (int region = 0; region < 4; region++)
			{
				s.Zukan.SetSeen((ushort)(idx + 1), region, false);
				s.Zukan.SetDisplayed(idx, region, false);
			}
		}
	}

	/// <summary>Clear only the normal seen flags, keeping
	/// caught/shiny/alpha (seen toggle is independent).</summary>
	private static void ClearDexSeenOnly(SaveFile sav, ushort species)
	{
		try
		{
			switch (sav)
			{
				case SAV9ZA za:
					var e9a = za.Zukan.GetEntry(species);
					for (byte f = 0; f < 32; f++)
						e9a.SetIsFormSeen(f, false);
					break;
				case SAV9SV sv:
					var paldea = sv.Zukan.DexPaldea.Get(species);
					for (byte f = 0; f < 32; f++)
						paldea.SetIsFormSeen(f, false);
					paldea.SetSeen(false);
					var kita = sv.Zukan.DexKitakami.Get(species);
					for (byte f = 0; f < 32; f++)
					{
						kita.SetSeenForm(f, false);
						kita.SetHeardForm(f, false);
						kita.SetCheckedForm(f, false);
					}
					break;
				case SAV8BS bs:
					if (bs.Zukan.GetState(species) < ZukanState8b.Caught)
						bs.Zukan.SetState(species, ZukanState8b.None);
					for (byte f = 0; f < Zukan8b.GetFormCount(species); f++)
						bs.Zukan.SetHasFormFlag(species, f, false, false);
					break;
				case SAV5 s: s.Zukan.SetSeen(species, 0, false); s.Zukan.SetSeen(species, 1, false); ClearDexFormSeen(s.Zukan.GetFormIndex(species), (i, sh) => s.Zukan.SetFormSeen(i, sh, false)); break;
				case SAV6XY s: s.Zukan.SetSeen(species, 0, false); s.Zukan.SetSeen(species, 1, false); ClearDexFormSeen(s.Zukan.GetFormIndex(species), (i, sh) => s.Zukan.SetFormSeen(i, sh, false)); break;
				case SAV6AO s: s.Zukan.SetSeen(species, 0, false); s.Zukan.SetSeen(species, 1, false); ClearDexFormSeen(s.Zukan.GetFormIndex(species), (i, sh) => s.Zukan.SetFormSeen(i, sh, false)); break;
				case SAV7 s: s.Zukan.SetSeen(species, 0, false); s.Zukan.SetSeen(species, 1, false); break;
				case SAV7b s: s.Zukan.SetSeen(species, 0, false); s.Zukan.SetSeen(species, 1, false); break;
				case SAV8SWSH s:
					for (byte f = 0; f < 32; f++)
					{
						try
						{
							s.Zukan.SetSeenRegion(species, f, 0, false);
							s.Zukan.SetSeenRegion(species, f, 1, false);
						}
						catch { break; }
					}
					break;
				case SAV4 s: s.Dex.SetSeen(species, false); try { s.Dex.SetForms(species, [0xFF]); } catch { } break;
				default: sav.SetSeen(species, false); break;
			}
		}
		catch { /* best effort */ }
	}

	private static void ClearDexCaughtOnly(SaveFile sav, ushort species)
	{
		try
		{
			switch (sav)
			{
				case SAV9ZA za:
					var e9a = za.Zukan.GetEntry(species);
					for (byte f = 0; f < 32; f++)
						e9a.SetIsFormCaught(f, false);
					e9a.SetLanguageFlagAll(false);
					e9a.ClearDisplay();
					break;
				case SAV9SV sv:
					sv.Zukan.DexPaldea.Get(species).ClearCaught();
					sv.Zukan.DexKitakami.Get(species).ClearCaught();
					break;
				case SAV8BS bs:
					if (bs.Zukan.GetState(species) >= ZukanState8b.Caught)
						bs.Zukan.SetState(species, ZukanState8b.Seen);
					break;
				case SAV5 s: s.Zukan.SetCaught(species, false); break;
				case SAV6XY s: s.Zukan.SetCaught(species, false); break;
				case SAV6AO s: s.Zukan.SetCaught(species, false); break;
				case SAV7 s: s.Zukan.SetCaught(species, false); break;
				case SAV7b s: s.Zukan.SetCaught(species, false); break;
				case SAV8SWSH s: s.Zukan.SetCaught(species, false); break;
				case SAV4 s: s.Dex.SetCaught(species, false); break;
				default: sav.SetCaught(species, false); break;
			}
		}
		catch { /* best effort; state read-back reports the truth */ }
	}

	private static void ClearDexShinyOnly(SaveFile sav, ushort species)
	{
		try
		{
			switch (sav)
			{
				case SAV9ZA za:
					var e9a = za.Zukan.GetEntry(species);
					for (byte f = 0; f < 32; f++)
						e9a.SetIsShinySeen(f, false);
					e9a.SetDisplayIsShiny(false);
					break;
				case SAV9SV sv:
					sv.Zukan.DexPaldea.Get(species).SetSeenIsShiny(false);
					sv.Zukan.DexKitakami.Get(species).SetIsModelSeen(true, false);
					break;
				case SAV8BS bs:
					bs.Zukan.GetGenderFlags(species, out bool m2, out bool f2, out _, out _);
					bs.Zukan.SetGenderFlags(species, m2, f2, false, false);
					for (byte f = 0; f < Zukan8b.GetFormCount(species); f++)
						bs.Zukan.SetHasFormFlag(species, f, true, false);
					break;
				case SAV5 s: s.Zukan.SetSeen(species, 2, false); s.Zukan.SetSeen(species, 3, false); ClearDexFormSeen(s.Zukan.GetFormIndex(species), (i, sh) => s.Zukan.SetFormSeen(i, sh, false), shinyOnly: true); break;
				case SAV6XY s: s.Zukan.SetSeen(species, 2, false); s.Zukan.SetSeen(species, 3, false); ClearDexFormSeen(s.Zukan.GetFormIndex(species), (i, sh) => s.Zukan.SetFormSeen(i, sh, false), shinyOnly: true); break;
				case SAV6AO s: s.Zukan.SetSeen(species, 2, false); s.Zukan.SetSeen(species, 3, false); ClearDexFormSeen(s.Zukan.GetFormIndex(species), (i, sh) => s.Zukan.SetFormSeen(i, sh, false), shinyOnly: true); break;
				case SAV7 s: s.Zukan.SetSeen(species, 2, false); s.Zukan.SetSeen(species, 3, false); ClearDexFormRegions7(s, species); break;
				case SAV7b s: s.Zukan.SetSeen(species, 2, false); s.Zukan.SetSeen(species, 3, false); ClearDexFormRegions7b(s, species); break;
				case SAV8SWSH s:
					for (byte f = 0; f < 32; f++)
					{
						try
						{
							s.Zukan.SetSeenRegion(species, f, 2, false);
							s.Zukan.SetSeenRegion(species, f, 3, false);
						}
						catch { break; }
					}
					s.Zukan.SetDisplayShiny(species, false);
					break;
				case SAV8LA la:
					try { la.PokedexSave.SetSelectedGenderForm(species, 0, false, false,
						la.PokedexSave.GetSelectedAlpha(species)); } catch { }
					break;
			}
		}
		catch { /* best effort */ }
	}

	private static void SetDexFlagsLA(SAV8LA la, ushort species, bool seen, bool caught, bool shiny)
	{
		var dex = la.PokedexSave;
		byte formCount = 1;
		try { formCount = Math.Max((byte)1, la.Personal[species].FormCount); } catch { }
		for (byte form = 0; form < formCount; form++)
		{
			if (!dex.HasFormStorage(species, form))
				continue;
			// Obtain flags: bit0 male / bit1 female / bit2 shiny-ish display
			// variants are game-managed; set/clear the whole byte via the
			// public flag APIs so seen/caught read back consistently.
			dex.SetPokeSeenInWildFlags(species, form, seen ? (byte)0xFF : (byte)0);
			dex.SetPokeObtainFlags(species, form, caught ? (byte)0xFF : (byte)0);
			dex.SetPokeCaughtInWildFlags(species, form, caught ? (byte)0xFF : (byte)0);
		}
		// Selected shiny/alpha must follow too, or a cleared
		// species still reads shiny-seen.
		try { dex.SetSelectedGenderForm(species, 0, false, shiny && seen, seen && caught); } catch { }
		try
		{
			dex.SetResearchTaskProgressByForce(species,
				PokedexResearchTaskType8a.CatchAlpha, seen && caught ? 1 : 0, 0);
		}
		catch { }
		if (seen)
		{
			try { dex.SetPokeHasBeenUpdated(species); } catch { }
		}
	}

	/// <summary>Batch-modify a selection. Null = leave that flag alone.</summary>
	public static string SetDexBatch(SaveFile sav, IReadOnlyCollection<ushort> species,
		bool? seen, bool? caught, bool? shinySeen)
		=> SetDexBatch(sav, species.Select(sp => new DexEntry(sp, sp)).ToList(),
			seen, caught, shinySeen);

	public static string SetDexBatch(SaveFile sav, IReadOnlyCollection<DexEntry> entries,
		bool? seen, bool? caught, bool? shinySeen, bool? alpha = null)
	{
		int ok = 0, fail = 0;
		foreach (var entry in entries)
		{
			var msg = SetDexFlags(sav, entry.Species, seen, caught, shinySeen,
				entry.Form, alpha);
			if (msg.Contains("失败") || msg.Contains("没有图鉴")
				|| (msg.Contains("不收录") && !msg.Contains("已清空显示")))
				fail++;
			else
				ok++;
		}
		return $"批量修改完成：{ok} 条已写入{(fail > 0 ? $"，{fail} 种失败" : "")}（导出 SAV 生效）。";
	}

	/// <summary>
	/// 获得全部图鉴： actually writes every in-game species' seen+caught
	/// (+gender/form/language, +shiny-seen when requested) via the
	/// generation's CompleteDex. Returns a read-back summary.
	/// </summary>
	public static string CompleteDex(SaveFile sav, bool shinyToo)
	{
		if (!sav.HasPokeDex)
			return "此版本没有图鉴数据。";
		var entries = DexSections(sav)
			.SelectMany(sec => sec.Entries)
			.GroupBy(e => (e.Species, e.Form))
			.Select(g => g.First())
			.ToList();
		int noStorage = entries.Count(e => !DexHasStorage(sav, e.Species));
		try
		{
			foreach (var entry in entries)
			{
				if (!DexHasStorage(sav, entry.Species))
					continue;
				bool shinyHere = shinyToo && DexShinyAvailable(sav, entry.Species);
				SetDexFlags(sav, entry.Species, true, true, shinyHere,
					entry.Form, alpha: sav is SAV8LA or SAV9ZA ? true : null);
			}
			if (sav is SAV3 s3)
				try { s3.NationalDex = true; } catch { }
			if (sav is SAV4 s4)
				try { s4.NationalDex = true; } catch { }
		}
		catch (Exception ex)
		{
			return $"获得全部图鉴失败：{ex.Message}";
		}
		int seen = 0, caught = 0, shiny = 0;
		foreach (var entry in entries)
		{
			var st = GetDexState(sav, entry.Species, entry.Form);
			if (st.Seen) seen++;
			if (st.Caught) caught++;
			if (st.ShinySeen) shiny++;
		}
		int locked = shinyToo ? entries.Count(e => DexHasStorage(sav, e.Species)
			&& !DexShinyAvailable(sav, e.Species)) : 0;
		int alphaDone = entries.Count(e =>
			GetDexState(sav, e.Species, e.Form).AlphaSeen);
		return $"全部完成：见 {seen}/{entries.Count} · 捕 {caught}/{entries.Count}"
			+ (shinyToo ? $" · 闪 {shiny}/{entries.Count}" : "")
			+ (sav is SAV8LA or SAV9ZA ? $" · 头 {alphaDone}/{entries.Count}" : "")
			+ (locked > 0 ? $"（{locked} 条锁闪未给闪光）" : "")
			+ (noStorage > 0 ? $"（{noStorage} 条本作图鉴不收录，未写入）" : "")
			+ "（已写入存档，导出 SAV 生效）";
	}

	/// <summary>
	/// Clear every dex state (seen + caught + shiny-seen + gender/
	/// form/language/display) for the given species only. Species
	/// shared with other sections clear there too (one flag set per
	/// species in the save; regional forms are separate entries).
	/// SV clears both dex blocks (Paldea + Kitakami/Blueberry):
	/// Zukan9.ClearDexEntryAll only clears the active block while
	/// the shiny read ORs both, which left shiny behind before.
	/// </summary>
	private static void ClearDexSpecies(SaveFile sav, IEnumerable<ushort> species)
	{
		foreach (var sp in species.Distinct())
		{
			// Read-only 其他 species (SwSh/SV): never write at all,
			// not even to clear.
			if (!DexHasStorage(sav, sp))
				continue;
			if (sav is SAV8LA la)
				SetDexFlagsLA(la, sp, false, false, false);
			else if (sav.Generation <= 3)
			{
				sav.SetSeen(sp, false);
				sav.SetCaught(sp, false);
			}
			else
			{
				if (sav is SAV9SV sv)
				{
					sv.Zukan.DexPaldea.ClearDexEntryAll(sp);
					sv.Zukan.DexKitakami.ClearDexEntryAll(sp);
				}
				else
					DexApply(sav, ops => ops.ClearEntry(sp));
				ClearDexShinyOnly(sav, sp);
				ClearDexCaughtOnly(sav, sp);
				ClearDexSeenOnly(sav, sp);
				if (sav is SAV9ZA za)
					za.Zukan.GetEntry(sp).SetIsSeenAlpha(false);
			}
		}
	}

	/// <summary>Clear every entry's whole species (all forms, all
	/// states incl. shiny/alpha) — never just the row's form, which
	/// left shiny/seen behind on multi-form species.</summary>
	private static void ClearDexEntries(SaveFile sav, IEnumerable<DexEntry> entries)
	{
		foreach (var entry in entries.GroupBy(e => e.Species).Select(g => g.First()))
		{
			if (!DexHasStorage(sav, entry.Species))
			{
				// 其他 read-only: clear the derived display only.
				ClearDerivedDexDisplay(sav, [entry.Species]);
				continue;
			}
			ClearDexSpecies(sav, [entry.Species]);
		}
	}

	/// <summary>
	/// 清空本图鉴： clear every state for this section's species
	/// only (shared species clear in other sections too, since the
	/// save stores one flag set per species).
	/// </summary>
	public static string ClearDexSection(SaveFile sav, DexSection section)
	{
		if (!sav.HasPokeDex)
			return "此版本没有图鉴数据。";
		try { ClearDexEntries(sav, section.Entries); }
		catch (Exception ex) { return $"清空{section.Name}图鉴失败：{ex.Message}"; }
		var (seen, caught, shiny, total) = DexSectionCompletion(sav, section);
		if (section.Entries.All(e => !DexHasStorage(sav, e.Species)))
			return $"{section.Name}显示已清空：见过 {seen}/{total} · 捕获 {caught}/{total}"
				+ "（本作图鉴不收录，只读，未写入存档；下次导入存档重新扫描拥有的宝可梦）。";
		return $"{section.Name}图鉴已清空：见过 {seen}/{total} · 捕获 {caught}/{total}"
			+ (sav.Generation >= 5 ? $" · 闪光见过 {shiny}/{total}" : "")
			+ "（已写入存档，导出 SAV 生效）";
	}

	/// <summary>
	/// Clear the whole dex: seen + caught + shiny-seen + gender/form/
	/// language/display flags, every species. A shiny-seen flag left
	/// behind without seen/caught is an impossible state (the game
	/// only registers shiny-seen together with seen), so clearing
	/// must remove it too. Clearing is safe in-game: the dex simply
	/// shows nothing seen/caught, like a fresh save; owned Pokémon
	/// are untouched and re-register when next obtained.
	/// </summary>
	public static string ClearDex(SaveFile sav)
	{
		if (!sav.HasPokeDex)
			return "此版本没有图鉴数据。";
		try
		{
			ClearDexEntries(sav, DexSections(sav).SelectMany(sec => sec.Entries));
			ClearDexSpecies(sav, DexSpecies(sav));
		}
		catch (Exception ex) { return $"清空图鉴失败：{ex.Message}"; }
		int seen = 0, caught = 0, shiny = 0;
		var all = DexSpecies(sav);
		foreach (var sp in all)
		{
			var st = GetDexState(sav, sp);
			if (st.Seen) seen++;
			if (st.Caught) caught++;
			if (st.ShinySeen) shiny++;
		}
		return $"图鉴已清空：见过 {seen}/{all.Count} · 捕获 {caught}/{all.Count}"
			+ (sav.Generation >= 5 ? $" · 闪光见过 {shiny}/{all.Count}" : "")
			+ "（已写入存档，导出 SAV 生效）";
	}

	// ---- 数据库生成合法化 (encounter/gift generation fixups) ----

	public static ulong RandomHomeTracker()
	{
		ulong tracker = 0;
		while (tracker == 0)
			tracker = ((ulong)(uint)Random.Shared.NextInt64(0, uint.MaxValue) << 32)
				| (uint)Random.Shared.NextInt64(0, uint.MaxValue);
		return tracker;
	}

	private static bool IsHomeGift(IEncounterTemplate enc) => enc switch
	{
		WA9 { IsHOMEGift: true } => true,
		WC9 { IsHOMEGift: true } => true,
		WA8 { IsHOMEGift: true } => true,
		WB8 { IsHOMEGift: true } => true,
		WC8 { IsHOMEGift: true } => true,
		_ => false,
	};

	/// <summary>
	/// Generate from a database encounter/gift and apply every fixup
	/// legality expects but ConvertToPKM leaves out: alpha, Z-A plus
	/// flags, fateful flag from the template, HOME tracker (set when
	/// required, zeroed when it must be zero), ribbon/mark cleanup via
	/// RibbonVerifier's own Fix (adds missing required ribbons, removes
	/// invalid ones), and the HOME shiny Volcanion data corrections.
	/// </summary>
	public static PKM GenerateLegal(IEncounterable enc, SaveFile sav)
	{
		var pk = enc.ConvertToPKM(sav);
		ApplyGeneratedFixups(pk, enc, sav);
		return pk;
	}

	public static void ApplyGeneratedFixups(PKM pk, IEncounterTemplate enc, SaveFile? sav)
	{
		ApplyEncounterAlpha(pk, enc);
		ApplyLegalPlusFlags(pk);

		// Fateful: exactly what the template says, never leftover state.
		try
		{
			if (enc is IFatefulEncounterReadOnly fateful)
				pk.FatefulEncounter = fateful.FatefulEncounter;
			else if (!pk.IsEgg)
				pk.FatefulEncounter = false;
		}
		catch { }

		// HOME tracker: required for HOME gifts / cross-context origins,
		// must be zero for eggs and same-context fresh encounters.
		if (pk is IHomeTrack home)
		{
			bool required;
			try { required = !pk.IsEgg && HomeTrackerUtil.IsRequired(enc, pk); }
			catch { required = IsHomeGift(enc); }
			if (required && home.Tracker == 0)
				home.Tracker = RandomHomeTracker();
			else if (!required && enc.Context == pk.Context)
				home.Tracker = 0;
		}
		if (IsHomeGift(enc) && sav is not null)
		{
			// HOME gifts arrive via HOME: current save is the handler.
			try
			{
				if (!string.Equals(pk.OriginalTrainerName, sav.OT, StringComparison.Ordinal))
				{
					pk.HandlingTrainerName = sav.OT;
					pk.HandlingTrainerGender = sav.Gender;
					pk.CurrentHandler = 1;
				}
			}
			catch { }
		}

		FixRibbonsAndMarks(pk);
		ApplyHomeShinyVolcanion(pk, enc);
		ApplyLegalPlusFlags(pk);
		try { pk.HealPP(); pk.ResetPartyStats(); pk.RefreshChecksum(); } catch { }
	}

	/// <summary>
	/// Ribbon/mark cleanup: RibbonVerifier.Fix adds missing required
	/// ribbons and removes invalid ones (iterated, since one fix can
	/// unlock another); illegal marks are cleared (legal marks kept,
	/// at most one encounter mark); a dangling affixed ribbon is reset.
	/// </summary>
	public static void FixRibbonsAndMarks(PKM pk)
	{
		for (int pass = 0; pass < 3; pass++)
		{
			try
			{
				var la = new LegalityAnalysis(pk);
				var args = new RibbonVerifierArguments(pk, la.EncounterMatch, la.Info.EvoChainsAllGens);
				Span<RibbonResult> results = stackalloc RibbonResult[RibbonVerifier.MaxRibbonCount];
				int count = RibbonVerifier.GetRibbonResults(args, results);
				if (count == 0)
					break;
				for (int i = 0; i < count; i++)
				{
					try { results[i].Fix(args); } catch { }
				}
			}
			catch { break; }
		}
		// Marks: clear illegal, keep legal, one encounter mark max.
		try
		{
			if (pk is IRibbonIndex ribbons)
			{
				var legal = LegalMarks(pk);
				bool keptEncounterMark = false;
				for (var mark = RibbonIndex.MarkLunchtime; mark <= RibbonIndex.MAX_COUNT - 1; mark++)
				{
					if (!ribbons.GetRibbon((int)mark))
						continue;
					bool isMark = IsEncounterMark(mark)
						|| mark is RibbonIndex.MarkJumbo or RibbonIndex.MarkMini
							or RibbonIndex.MarkItemfinder or RibbonIndex.MarkPartner
							or RibbonIndex.MarkGourmand or RibbonIndex.MarkAlpha
							or RibbonIndex.MarkMightiest or RibbonIndex.MarkTitan;
					if (!isMark)
						continue;
					if (!legal.Contains(mark)
						|| (IsEncounterMark(mark) && keptEncounterMark))
						ribbons.SetRibbon((int)mark, false);
					else if (IsEncounterMark(mark))
						keptEncounterMark = true;
				}
			}
		}
		catch { }
		try
		{
			if (pk is IRibbonSetAffixed affixed && affixed.AffixedRibbon >= 0
				&& pk is IRibbonIndex idx
				&& !idx.GetRibbon(affixed.AffixedRibbon))
				affixed.AffixedRibbon = AffixedRibbon.None;
		}
		catch { }
	}

	/// <summary>
	/// HOME shiny Volcanion (WA9 CardID 9034): the template conversion
	/// leaves non-perfect IVs random (HomeBaseIV only covers the ZA
	/// starters 9031-9033), may substitute the save OT when the redeem
	/// language has no OT slot, and never sets a HOME tracker.
	/// Fixed data: IV 20/31/20/31/20/31, Modest, Lv50, OT HOME,
	/// ID 260427, Cherish Ball, Souvenir ribbon (+Classic when the
	/// template carries it), ZA origin mark, tracker set.
	/// </summary>
	public static bool ApplyHomeShinyVolcanion(PKM pk, IEncounterTemplate enc)
	{
		bool isVolcanionGift = pk.Species == (int)global::PKHeX.Core.Species.Volcanion
			&& enc is WA9 { CardID: 9034 };
		if (!isVolcanionGift)
			return false;
		pk.IV_HP = 20; pk.IV_ATK = 31; pk.IV_DEF = 20;
		pk.IV_SPA = 31; pk.IV_SPD = 20; pk.IV_SPE = 31;
		pk.Nature = Nature.Modest;
		try { pk.StatAlignment = Nature.Modest; } catch { }
		pk.CurrentLevel = 50;
		try { pk.MetLevel = 50; } catch { }
		pk.OriginalTrainerName = "HOME";
		try
		{
			if (pk.GetDisplayTID() != 260427)
				pk.SetDisplayID(260427, pk.GetDisplaySID());
		}
		catch { }
		pk.Ball = (byte)global::PKHeX.Core.Ball.Cherish;
		pk.FatefulEncounter = true;
		if (pk is PA9)
			pk.Version = GameVersion.ZA; // 密阿雷（Z-A）来源标记
		if (pk is IRibbonSetEvent4 event4)
		{
			event4.RibbonSouvenir = true; // 纪念奖章
			if (enc is IRibbonSetEvent4 giftRibbons && giftRibbons.RibbonClassic)
				event4.RibbonClassic = true;
		}
		if (pk is IRibbonSetAffixed affixed)
			affixed.AffixedRibbon = -1; // no affixed ribbon (Souvenir affixed is illegal here)
		if (pk is IHomeTrack home && home.Tracker == 0)
			home.Tracker = RandomHomeTracker();
		try { pk.SetIsShiny(true); } catch { }
		return true;
	}

	// ---- 插件： 一键自动合法 (AutoMod-style) ----

	public static int LegalityIssueCount(PKM pk, SaveFile? sav, bool isParty)
	{
		try
		{
			var origin = isParty ? StorageSlotType.Party : StorageSlotType.Box;
			var la = sav is null
				? new LegalityAnalysis(pk, origin)
				: new LegalityAnalysis(pk, sav.Personal, origin);
			if (la.Valid || IsOnlyCustomGiftDbGap(pk, la))
				return 0;
			return Math.Max(1, la.Results.Count(r => !r.Valid && !IsCustomGiftDbGap(pk, r)));
		}
		catch { return int.MaxValue; }
	}

	private static void FixMovesLegal(PKM pk, SaveFile? sav, ushort[] preferred)
	{
		try
		{
			var la = sav is null ? new LegalityAnalysis(pk) : new LegalityAnalysis(pk, sav.Personal);
			Span<ushort> suggested = stackalloc ushort[4];
			la.GetSuggestedCurrentMoves(suggested);
			var learnable = LearnableMoves(pk, sav);
			var chosen = new ushort[4];
			var used = new HashSet<ushort>();
			int slot = 0;
			foreach (var move in preferred.Concat(suggested.ToArray()))
			{
				if (slot >= 4)
					break;
				if (move != 0 && CanLearn(learnable, move) && used.Add(move))
					chosen[slot++] = move;
			}
			pk.Move1 = chosen[0]; pk.Move2 = chosen[1];
			pk.Move3 = chosen[2]; pk.Move4 = chosen[3];
			if (pk.Format >= 6)
			{
				Span<ushort> relearn = stackalloc ushort[4];
				try
				{
					la.GetSuggestedRelearnMovesFromEncounter(relearn);
					pk.RelearnMove1 = relearn[0]; pk.RelearnMove2 = relearn[1];
					pk.RelearnMove3 = relearn[2]; pk.RelearnMove4 = relearn[3];
				}
				catch { }
			}
		}
		catch { }
		ApplyLegalPlusFlags(pk);
		try { pk.HealPP(); } catch { }
	}

	/// <summary>
	/// AutoMod-style legalize: (1) in-place fixups on a clone (moves,
	/// ribbons/marks, fateful, tracker, plus flags, ball), then
	/// (2) encounter regeneration preserving species/form/shiny/gender/
	/// nature/IVs/EVs/level/nickname/held item/ball variants, same
	/// context first then cross-generation with HOME bookkeeping.
	/// Returns the best candidate (null when nothing improved).
	/// </summary>
	public static (PKM? Fixed, string Message) AutoLegalize(PKM orig, SaveFile sav, bool isParty = false)
	{
		int origIssues = LegalityIssueCount(orig, sav, isParty);
		if (origIssues == 0)
			return (null, "已经是合法的，无需修复。");

		ushort species = orig.Species;
		byte form = orig.Form;
		bool shiny = orig.IsShiny;
		byte gender = orig.Gender;
		byte level = orig.CurrentLevel;
		var nature = orig.Nature;
		var statNature = orig.StatAlignment;
		int[] ivs = [orig.IV_HP, orig.IV_ATK, orig.IV_DEF, orig.IV_SPA, orig.IV_SPD, orig.IV_SPE];
		int[] evs = [orig.EV_HP, orig.EV_ATK, orig.EV_DEF, orig.EV_SPA, orig.EV_SPD, orig.EV_SPE];
		ushort[] moves = [orig.Move1, orig.Move2, orig.Move3, orig.Move4];
		bool nicknamed = orig.IsNicknamed;
		string nickname = orig.Nickname;
		int heldItem = orig.HeldItem;
		byte ball = orig.Ball;
		byte friendship = orig.OriginalTrainerFriendship;
		int abilityNumber = orig.AbilityNumber;
		byte hyperFlags = orig is IHyperTrain ht ? ht.HyperTrainFlags : (byte)0;

		PKM? best = null;
		int bestIssues = origIssues;
		void Consider(PKM candidate)
		{
			int issues = LegalityIssueCount(candidate, sav, isParty);
			if (issues < bestIssues)
			{
				best = candidate;
				bestIssues = issues;
			}
		}

		// 1) In-place fixups.
		try
		{
			var clone = orig.Clone();
			FixMovesLegal(clone, sav, moves);
			if (clone.Ball == 0)
				clone.Ball = (byte)global::PKHeX.Core.Ball.Poke;
			try
			{
				var la = new LegalityAnalysis(clone);
				var enc = la.EncounterMatch;
				if (enc is IFatefulEncounterReadOnly fateful)
					clone.FatefulEncounter = fateful.FatefulEncounter;
				if (clone is IHomeTrack home)
				{
					bool required = !clone.IsEgg && HomeTrackerUtil.IsRequired(enc, clone);
					if (required && home.Tracker == 0)
						home.Tracker = RandomHomeTracker();
					else if (!required && clone.IsEgg)
						home.Tracker = 0;
				}
			}
			catch { }
			FixRibbonsAndMarks(clone);
			ApplyLegalPlusFlags(clone);
			Consider(clone);
			if (bestIssues == 0)
				return (best, "修复完成：已修正招式/缎带/证章/命运标记/HOME追踪等，现在合法了。");
		}
		catch { /* fall through to regeneration */ }

		// 2) Regeneration preserving traits.
		var criteria = new EncounterCriteria
		{
			Shiny = shiny ? Shiny.Always : Shiny.Never,
			Nature = (int)nature < 25 ? nature : Nature.Random,
			IV_HP = (sbyte)Math.Clamp(ivs[0], 0, 31),
			IV_ATK = (sbyte)Math.Clamp(ivs[1], 0, 31),
			IV_DEF = (sbyte)Math.Clamp(ivs[2], 0, 31),
			IV_SPA = (sbyte)Math.Clamp(ivs[3], 0, 31),
			IV_SPD = (sbyte)Math.Clamp(ivs[4], 0, 31),
			IV_SPE = (sbyte)Math.Clamp(ivs[5], 0, 31),
		};
		int tried = 0;

		void ApplyPreserved(PKM pk)
		{
			pk.IV_HP = ivs[0]; pk.IV_ATK = ivs[1]; pk.IV_DEF = ivs[2];
			pk.IV_SPA = ivs[3]; pk.IV_SPD = ivs[4]; pk.IV_SPE = ivs[5];
			pk.EV_HP = evs[0]; pk.EV_ATK = evs[1]; pk.EV_DEF = evs[2];
			pk.EV_SPA = evs[3]; pk.EV_SPD = evs[4]; pk.EV_SPE = evs[5];
			if (pk.Format >= 8 && (int)statNature < 25)
				try { pk.StatAlignment = statNature; } catch { }
			if (pk is IHyperTrain hyper && hyperFlags != 0)
				try { hyper.HyperTrainFlags = hyperFlags; } catch { }
			try { if (pk.Gender != gender) pk.SetGender(gender); } catch { }
			try { pk.RefreshAbility(abilityNumber >> 1); } catch { }
			if (heldItem > 0 && heldItem <= pk.MaxItemID)
				pk.HeldItem = heldItem;
			try { pk.OriginalTrainerFriendship = friendship; } catch { }
			if (nicknamed && nickname.Length > 0)
				try { pk.SetNickname(nickname); } catch { }
			FixMovesLegal(pk, sav, moves);
			if (level > pk.CurrentLevel)
				pk.CurrentLevel = level;
		}

		void ConsiderEncounter(IEncounterable enc, ITrainerInfo trainer)
		{
			if (bestIssues == 0 || tried >= 160)
				return;
			if (enc.Species != species || enc.Form != form)
				return;
			tried++;
			PKM generated;
			try
			{
				generated = enc is IEncounterConvertible convertible
					? convertible.ConvertToPKM(trainer, criteria)
					: enc.ConvertToPKM(trainer);
			}
			catch { return; }
			if (generated.Species != species)
				return;
			if (generated.GetType() != orig.GetType())
			{
				PKM? converted;
				try { converted = EntityConverter.ConvertToType(generated, orig.GetType(), out _); }
				catch { return; }
				if (converted is null)
					return;
				generated = converted;
			}
			bool transferred = enc.Context != orig.Context;
			foreach (bool preserveBall in new[] { true, false })
			{
				foreach (bool forceShiny in new[] { false, true })
				{
					if (bestIssues == 0)
						return;
					if (forceShiny && generated.IsShiny == shiny)
						continue;
					var candidate = generated.Clone();
					try
					{
						ApplyPreserved(candidate);
						if (preserveBall && ball != 0)
							candidate.Ball = ball;
						if (forceShiny)
							try { candidate.SetIsShiny(shiny); } catch { }
						// Generated fixups (alpha/plus/fateful/tracker/ribbons),
						// then re-apply preserved traits ribbons may depend on.
						ApplyGeneratedFixups(candidate, enc, sav);
						ApplyPreserved(candidate);
						if (transferred && candidate is IHomeTrack home && home.Tracker == 0)
							home.Tracker = RandomHomeTracker();
						if (transferred)
						{
							try
							{
								candidate.HandlingTrainerName = sav.OT;
								candidate.CurrentHandler = 1;
							}
							catch { }
						}
						FixRibbonsAndMarks(candidate);
						ApplyLegalPlusFlags(candidate);
						candidate.HealPP();
					}
					catch { continue; }
					Consider(candidate);
				}
			}
		}

		try
		{
			var template = orig.Clone();
			template.Species = species;
			template.Form = form;
			var versions = new List<GameVersion>();
			foreach (var v in new[] { sav.Version, orig.Version })
				if (v.Context == orig.Context && !versions.Contains(v))
					versions.Add(v);
			try
			{
				foreach (var v in GameUtil.GetVersionsInGeneration(orig.Context, orig.Version))
					if (!versions.Contains(v))
						versions.Add(v);
			}
			catch { }
			foreach (var enc in EncounterMovesetGenerator.GenerateEncounters(
				template, ReadOnlyMemory<ushort>.Empty, versions.ToArray()))
			{
				if (bestIssues == 0 || tried >= 90)
					break;
				ConsiderEncounter(enc, sav);
			}
		}
		catch { /* cross-generation below */ }

		if (bestIssues > 0)
		{
			try
			{
				var encounters = SearchEncounters([species], new DbFilters(), 300)
					.Where(e => e.Context != orig.Context)
					.OrderByDescending(e => e.Generation)
					.ToList();
				foreach (var enc in encounters)
				{
					if (bestIssues == 0 || tried >= 160)
						break;
					ITrainerInfo trainer = sav;
					try
					{
						string otName = string.IsNullOrWhiteSpace(orig.OriginalTrainerName)
							? "PKHeX" : orig.OriginalTrainerName;
						var blank = BlankSaveFile.Get(enc.Context, otName,
							(LanguageID)Math.Clamp(orig.Language, 1, 10));
						blank.SetDisplayID(orig.GetDisplayTID(), orig.GetDisplaySID());
						if (blank.OT == sav.OT && blank.GetDisplayTID() == sav.GetDisplayTID())
							blank.SetDisplayID(orig.GetDisplayTID() + 1, orig.GetDisplaySID());
						trainer = blank;
					}
					catch { }
					ConsiderEncounter(enc, trainer);
				}
			}
			catch { }
		}

		if (best is null)
			return (null, $"未能自动修复（仍有 {origIssues} 项问题）。可以尝试在数据库里重新生成这只宝可梦。");
		return bestIssues == 0
			? (best, "修复完成：已按合法相遇重新生成并保留主要特征，现在合法了。")
			: (best, $"已尽量修复：问题从 {origIssues} 项减少到 {bestIssues} 项，剩余问题见合法性列表。");
	}

	// ---- 盒子操作： 整盒交换 / 移到另一盒 ----

	/// <summary>
	/// Swap two whole boxes: every slot (cloned first, so neither side
	/// is clobbered mid-swap), plus box names / wallpapers when the
	/// save exposes those interfaces. No-op for same/out-of-range boxes.
	/// </summary>
	public static void SwapBoxes(SaveFile sav, int boxA, int boxB)
	{
		if (boxA == boxB
			|| boxA < 0 || boxA >= sav.BoxCount
			|| boxB < 0 || boxB >= sav.BoxCount)
			return;
		var a = new List<PKM>(sav.BoxSlotCount);
		var b = new List<PKM>(sav.BoxSlotCount);
		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			a.Add(sav.GetBoxSlotAtIndex(boxA, slot).Clone());
			b.Add(sav.GetBoxSlotAtIndex(boxB, slot).Clone());
		}
		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			sav.SetBoxSlotAtIndex(b[slot], boxA, slot, EntityImportSettings.SlotTransition);
			sav.SetBoxSlotAtIndex(a[slot], boxB, slot, EntityImportSettings.SlotTransition);
		}
		if (sav is IBoxDetailName named)
		{
			try
			{
				string nameA = named.GetBoxName(boxA);
				string nameB = named.GetBoxName(boxB);
				named.SetBoxName(boxA, nameB);
				named.SetBoxName(boxB, nameA);
			}
			catch { /* name limits/encoding per version; slots already swapped */ }
		}
		if (sav is IBoxDetailWallpaper wallpaper)
		{
			try
			{
				int wallpaperA = wallpaper.GetBoxWallpaper(boxA);
				int wallpaperB = wallpaper.GetBoxWallpaper(boxB);
				wallpaper.SetBoxWallpaper(boxA, wallpaperB);
				wallpaper.SetBoxWallpaper(boxB, wallpaperA);
			}
			catch { /* unsupported range on this version; slots already swapped */ }
		}
	}

	/// <summary>
	/// Move one box slot's Pokémon to the first empty slot of another
	/// box and clear the source. Returns null on success, else a
	/// user-facing error (same box / empty source / target full).
	/// </summary>
	public static string? MoveBoxSlotToBox(SaveFile sav, int sourceBox,
		int sourceSlot, int targetBox)
	{
		if (sourceBox == targetBox)
			return "源盒子与目标盒子相同，无需移动。";
		if (sourceBox < 0 || sourceBox >= sav.BoxCount
			|| targetBox < 0 || targetBox >= sav.BoxCount
			|| sourceSlot < 0 || sourceSlot >= sav.BoxSlotCount)
			return "盒子或位置超出范围。";
		PKM pk;
		try { pk = sav.GetBoxSlotAtIndex(sourceBox, sourceSlot); }
		catch (Exception ex) { return $"移动失败：{ex.Message}"; }
		if (pk.Species == 0)
			return "源位置是空的，没有可移动的宝可梦。";
		int targetSlot = -1;
		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			try
			{
				if (sav.GetBoxSlotAtIndex(targetBox, slot).Species == 0)
				{
					targetSlot = slot;
					break;
				}
			}
			catch { /* unreadable slot counts as occupied */ }
		}
		if (targetSlot < 0)
			return $"目标盒子 {targetBox + 1} 已满，无法移动。";
		try
		{
			sav.SetBoxSlotAtIndex(pk.Clone(), targetBox, targetSlot,
				EntityImportSettings.SlotTransition);
			sav.SetBoxSlotAtIndex(sav.BlankPKM, sourceBox, sourceSlot,
				EntityImportSettings.SlotTransition);
		}
		catch (Exception ex)
		{
			return $"移动失败：{ex.Message}";
		}
		return null;
	}
}
