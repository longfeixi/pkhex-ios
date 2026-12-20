using PKHeX.Core;

// Smoke test: exercises every PKHeX.Core API the MAUI app uses, on a blank
// Scarlet save, so API misuse fails here (Linux) instead of on macOS CI.

static void Check(bool condition, string what)
{
    Console.WriteLine($"{(condition ? "PASS" : "FAIL")}: {what}");
    if (!condition) Environment.Exit(1);
}

// Chinese strings
var strings = GameInfo.GetStrings("zh-Hans");
Check(strings.specieslist.Length > 1000, $"zh-Hans species list ({strings.specieslist.Length})");
Console.WriteLine($"  species 25 = {strings.specieslist[25]}, move 85 = {strings.movelist[85]}, nature 3 = {strings.natures[3]}");
Check(strings.natures.Length >= 25, "natures list");

// Blank save creation + metadata the app displays.
// Gen7 USUM blank saves round-trip through Write/GetSaveFile; a blank Gen9
// save has no real Swish blocks, so it is only checked for construction below.
var sav = BlankSaveFile.Get(GameVersion.US, "测试训练家", LanguageID.ChineseS);
Console.WriteLine($"  save type={sav.GetType().Name} version={sav.Version} gen={sav.Generation} OT={sav.OT} boxes={sav.BoxCount}x{sav.BoxSlotCount} party={sav.PartyCount}");
Check(sav.Generation == 7, "blank USUM save generation");

var sav9 = BlankSaveFile.Get(GameVersion.SL, "测试训练家", LanguageID.ChineseS);
var pk9 = sav9.BlankPKM;
pk9.Species = 906; // Sprigatito
pk9.Language = (int)LanguageID.ChineseS;
pk9.Nickname = SpeciesName.GetSpeciesNameGeneration(906, pk9.Language, pk9.Format);
pk9.CurrentLevel = 5;
pk9.RefreshChecksum();
sav9.SetPartySlotAtIndex(pk9, 0);
Check(sav9.PartyCount == 1 && sav9.GetPartySlotAtIndex(0).Species == 906, $"blank SV party insert ({pk9.Nickname})");
Check(GameInfo.GetVersionName(sav.Version).Length > 0, "version name lookup");
_ = sav.PlayTimeString;

// Build a Pikachu in party slot 0 the same way the editor edits entities
var pk = sav.BlankPKM;
pk.Species = 25; // Pikachu
pk.Form = 0;
pk.Language = (int)LanguageID.ChineseS;
pk.Nickname = "皮卡丘";
pk.IsNicknamed = true;
pk.CurrentLevel = 50;
pk.Nature = Nature.Adamant;
pk.StatAlignment = Nature.Adamant;
pk.RefreshAbility(0);
pk.IV_HP = pk.IV_ATK = pk.IV_DEF = pk.IV_SPA = pk.IV_SPD = pk.IV_SPE = 31;
pk.EV_ATK = 252; pk.EV_SPE = 252; pk.EV_HP = 4;
pk.Move1 = 85; // Thunderbolt
pk.Move2 = 98; // Quick Attack
pk.ResetPartyStats();
pk.RefreshChecksum();
sav.SetPartySlotAtIndex(pk, 0);
Check(sav.PartyCount == 1, "party count after insert");

// Box slot round-trip
var boxPk = sav.BlankPKM;
boxPk.Species = 133; // Eevee
boxPk.Language = (int)LanguageID.ChineseS;
boxPk.Nickname = SpeciesName.GetSpeciesNameGeneration(133, boxPk.Language, boxPk.Format);
boxPk.CurrentLevel = 20;
boxPk.RefreshChecksum();
sav.SetBoxSlotAtIndex(boxPk, 0, 0);
var readBack = sav.GetBoxSlotAtIndex(0, 0);
Check(readBack.Species == 133 && readBack.CurrentLevel == 20, $"box read-back species={readBack.Species} lv={readBack.CurrentLevel} nick={readBack.Nickname}");

// Serialize + re-parse (the app's export/import path)
var bytes = sav.Write().ToArray();
Console.WriteLine($"  serialized {bytes.Length} bytes");
// NOTE: SaveUtil.GetSaveFile recognition requires a real save's footer/hash,
// which a blank save lacks, so re-parse via the concrete type here. Real
// user saves carry the footer in the buffer and Write() preserves it.
var reparsed = new SAV7USUM(bytes);
Check(reparsed is not null, "SAV7USUM re-parse of written bytes");
var party = reparsed!.GetPartySlotAtIndex(0);
Console.WriteLine($"  party[0] species={party.Species} nick={party.Nickname} lv={party.CurrentLevel} shiny={party.IsShiny} nature={party.Nature} ability={party.Ability} IVs={party.IV_HP}/{party.IV_ATK}/{party.IV_DEF}/{party.IV_SPA}/{party.IV_SPD}/{party.IV_SPE} moves={party.Move1},{party.Move2}");
Check(party.Species == 25 && party.CurrentLevel == 50 && party.IV_ATK == 31 && party.Move1 == 85, "party edit round-trip");

// Edit after re-parse, like the app does, then write again
party.CurrentLevel = 100;
party.Nickname = "雷丘预备役";
party.ResetPartyStats();
party.RefreshChecksum();
reparsed.SetPartySlotAtIndex(party, 0);
var bytes2 = reparsed.Write().ToArray();
var reparsed2 = new SAV7USUM(bytes2);
Check(reparsed2.GetPartySlotAtIndex(0).CurrentLevel == 100, "level edit round-trip");

// Legality analysis (app shows Valid + results)
var la = new LegalityAnalysis(reparsed2.GetPartySlotAtIndex(0), reparsed2.Personal);
Console.WriteLine($"  legality parsed={la.Parsed} valid={la.Valid} results={la.Results.Count}");

// Unrecognized data must return null, not throw (app error path)
var garbage = SaveUtil.GetSaveFile(new byte[4096], "main");
Check(garbage is null, "garbage data returns null");

// Gen5 blank save IS recognized by GetSaveFile after Write (fixed size)
var sav5 = BlankSaveFile.Get(GameVersion.B, "测试", LanguageID.ChineseS);
var sav5Back = SaveUtil.GetSaveFile(sav5.Write().ToArray(), "test.sav");
Check(sav5Back is not null && sav5Back.Generation == 5, "Gen5 blank save GetSaveFile round-trip");

// Optional: real save file passed as first argument
// (e.g. PKHeX repo Tests/PKHeX.Core.Tests/TestData/SM Project 802.main)
if (args.Length > 0)
{
    var realBytes = File.ReadAllBytes(args[0]);
    var real = SaveUtil.GetSaveFile((byte[])realBytes.Clone(), Path.GetFileName(args[0]));
    Check(real is not null, $"real save recognized: {args[0]}");
    real!.Metadata.SetExtraInfo(Path.GetFileName(args[0]));
    Console.WriteLine($"  real: type={real.GetType().Name} version={real.Version} gen={real.Generation} OT={real.OT} time={real.PlayTimeString} party={real.PartyCount} boxes={real.BoxCount} checksumsValid={real.ChecksumsValid} versionValid={real.IsVersionValid()}");
    Check(real.IsVersionValid(), "real save version valid");
    if (real.PartyCount > 0)
    {
        var first = real.GetPartySlotAtIndex(0);
        Console.WriteLine($"  real party[0]: {strings.specieslist[first.Species]} Lv.{first.CurrentLevel} nick={first.Nickname} shiny={first.IsShiny}");
        var laReal = new LegalityAnalysis(first, real.Personal, StorageSlotType.Party);
        Console.WriteLine($"  real legality: parsed={laReal.Parsed} valid={laReal.Valid}");
        // Edit + export + re-import, exactly like the app
        first.CurrentLevel = 100;
        first.SetNickname("冒烟测试");
        first.ResetPartyStats();
        first.RefreshChecksum();
        real.SetPartySlotAtIndex(first, 0, EntityImportSettings.SlotTransition);
    }
    var exported = real.Write().ToArray();
    var reimported = SaveUtil.GetSaveFile(exported, Path.GetFileName(args[0]));
    Check(reimported is not null, "real save export re-import recognized");
    if (real.PartyCount > 0)
    {
        var check = reimported!.GetPartySlotAtIndex(0);
        Check(check.CurrentLevel == 100 && check.Nickname == "冒烟测试",
            $"real save edit round-trip lv={check.CurrentLevel} nick={check.Nickname}");
    }
}

Console.WriteLine("ALL SMOKE TESTS PASSED");
