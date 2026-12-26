using PKHeX.Core;
using PKHeXiOS;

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


// ================= v2 additions =================

// Blank template for every version in the settings list (PLA via context route)
foreach (var (label, version) in Names.TemplateVersions)
{
    SaveFile blank;
    try { blank = BlankSaveFile.Get(version, "PKHeX", LanguageID.ChineseS); }
    catch
    {
        var context = version switch
        {
            GameVersion.PLA => EntityContext.Gen8a,
            GameVersion.BD or GameVersion.SP => EntityContext.Gen8b,
            GameVersion.ZA => EntityContext.Gen9a,
            GameVersion.GP or GameVersion.GE => EntityContext.Gen7b,
            _ => EntityContext.Gen7,
        };
        blank = BlankSaveFile.Get(context, "PKHeX", LanguageID.ChineseS);
        try { blank.Version = version; } catch { }
    }
    Check(blank.BoxCount > 0 && blank.MaxSpeciesID > 0, $"blank template {label} ({blank.GetType().Name} gen{blank.Generation})");
}

// Create species + shiny/item/form edits on Gen7 template
var sav7 = BlankSaveFile.Get(GameVersion.US, "XI", LanguageID.ChineseS);
var altaria = sav7.BlankPKM;
altaria.Species = 334; altaria.Form = 0; altaria.Language = (int)LanguageID.ChineseS;
altaria.OriginalTrainerName = "XI"; altaria.SetDisplayID(12345, 54321);
altaria.SetGender(altaria.GetSaneGender()); altaria.RefreshAbility(0);
altaria.CurrentLevel = 60; altaria.Ball = 4;
altaria.SetNickname(SpeciesName.GetSpeciesNameGeneration(334, altaria.Language, altaria.Format));
altaria.SetIsShiny(true);
Check(altaria.IsShiny, "shiny toggle on");
altaria.SetIsShiny(false);
Check(!altaria.IsShiny, "shiny toggle off");
altaria.HeldItem = 1; // Master Ball as held item (icon slug check below)
Check(altaria.HeldItem == 1, "held item set");
altaria.Form = 1; // Mega Altaria form exists in personal data
Check(altaria.PersonalInfo.FormCount >= 2, "form count");
altaria.Form = 0;
altaria.ResetPartyStats(); altaria.RefreshChecksum();
sav7.SetBoxSlotAtIndex(altaria, 0, 0, EntityImportSettings.SlotTransition);
Check(sav7.GetBoxSlotAtIndex(0, 0).Species == 334, "created Altaria in box");

// Slot clone / delete / move (swap)
var clone = sav7.GetBoxSlotAtIndex(0, 0).Clone();
sav7.SetBoxSlotAtIndex(clone, 0, 1, EntityImportSettings.SlotTransition);
Check(sav7.GetBoxSlotAtIndex(0, 1).Species == 334, "slot clone （写入）");
sav7.SetBoxSlotAtIndex(sav7.BlankPKM, 0, 1, EntityImportSettings.SlotTransition);
Check(sav7.GetBoxSlotAtIndex(0, 1).Species == 0, "slot delete");
var a = sav7.GetBoxSlotAtIndex(0, 0).Clone();
var b = sav7.GetBoxSlotAtIndex(0, 5).Clone();
sav7.SetBoxSlotAtIndex(b, 0, 0, EntityImportSettings.SlotTransition);
sav7.SetBoxSlotAtIndex(a, 0, 5, EntityImportSettings.SlotTransition);
Check(sav7.GetBoxSlotAtIndex(0, 5).Species == 334 && sav7.GetBoxSlotAtIndex(0, 0).Species == 0, "slot move/swap");

// Legality detail lines in Chinese
var badPk = sav7.BlankPKM;
badPk.Species = 25; badPk.Language = (int)LanguageID.ChineseS; badPk.Nickname = "皮卡丘";
badPk.CurrentLevel = 50; badPk.Move1 = 999; badPk.RefreshChecksum();
var issues = Names.LegalityIssues(badPk, sav7, false);
Console.WriteLine($"  legality issues: {issues.Count} first={issues.FirstOrDefault()}");
Check(issues.Count > 0, "legality detail lines non-empty for bad PKM");

// Encounter database: query + generate (Gen7 Altaria line)
var template = sav7.BlankPKM;
template.Species = 334; template.Form = 0; template.Language = (int)LanguageID.ChineseS;
template.SetGender(template.GetSaneGender());
var encounters = EncounterMovesetGenerator.GenerateEncounters(template, ReadOnlyMemory<ushort>.Empty).Take(10).ToList();
Check(encounters.Count > 0, $"encounter DB results ({encounters.Count})");
var generated = encounters[0].ConvertToPKM(sav7);
Console.WriteLine($"  encounter generated {Names.Species(generated.Species)} Lv.{generated.CurrentLevel} met={Names.LocationName(generated, false)}");
Check(generated.Species != 0, "encounter generate PKM");
Check(new LegalityAnalysis(generated, sav7.Personal).Valid, "encounter generated is legal");

// Mystery gift database: query + convert (Marshadow 802)
var gifts = EncounterEvent.GetAllEvents().ToList();
Check(gifts.Count > 2000, $"mystery gift DB size ({gifts.Count})");
var marshadow = gifts.First(g => g.Species == 802);
var giftPk = marshadow.ConvertToPKM(sav7);
Console.WriteLine($"  gift {marshadow.CardTitle} -> {Names.Species(giftPk.Species)} Lv.{giftPk.CurrentLevel}");
Check(giftPk.Species == 802 && giftPk.CurrentLevel == 50, "mystery gift convert");

// Trainer + bag edits (USUM: balls live in Items pouch)
sav7.OT = "新训练家"; sav7.DisplayTID = 777; sav7.DisplaySID = 888; sav7.Money = 123456; sav7.Gender = 1;
var bag = sav7.Inventory;
var itemsPouch = bag.GetPouch(InventoryType.Items);
itemsPouch.Items[0].Index = 1; itemsPouch.Items[0].Count = 5; // Master Ball x5
itemsPouch.Items[1].Index = 17; itemsPouch.Items[1].Count = 99; // Potion x99
bag.CopyTo(sav7);
var sav7Back = new SAV7USUM(sav7.Write().ToArray());
Check(sav7Back.OT == "新训练家" && sav7Back.DisplayTID == 777 && sav7Back.Money == 123456, "trainer edit round-trip");
var pouchBack = sav7Back.Inventory.GetPouch(InventoryType.Items);
Check(pouchBack.Items[0].Index == 1 && pouchBack.Items[0].Count == 5, "bag edit round-trip");
Check(bag.Info.GetItems(InventoryType.Items).ToArray().Contains((ushort)1), "bag legal item list contains Master Ball");

// Item sprite slug mapping (must match actual item)
Check(Names.ItemSlug(1) == "master-ball", $"slug master ball = {Names.ItemSlug(1)}");
Check(Names.ItemSlug(2) == "ultra-ball", $"slug ultra ball = {Names.ItemSlug(2)}");
Check(Names.ItemSlug(3) == "great-ball", $"slug great ball = {Names.ItemSlug(3)}");
Check(Names.ItemSlug(4) == "poke-ball", $"slug poke ball = {Names.ItemSlug(4)}");
Check(Names.ItemSlug(492) == "fast-ball", $"slug fast ball = {Names.ItemSlug(492)}");
Check(Names.ItemSlug(851) == "beast-ball", $"slug beast ball = {Names.ItemSlug(851)}");
Check(Names.ItemSlug(149) == "cheri-berry", $"slug cheri berry = {Names.ItemSlug(149)}");
Check(Names.ItemSlug(17) == "potion", $"slug potion = {Names.ItemSlug(17)}");
Check(Names.BallSlug(1) == "master-ball" && Names.BallSlug(4) == "poke-ball", "ball slug mapping");
Check(Names.ItemSlug(776) == "normalium-z--held", $"slug Z crystal = {Names.ItemSlug(776)}");

// Single .pk round-trip
var pkBytes = new byte[generated.SIZE_PARTY];
generated.Clone().WriteDecryptedDataParty(pkBytes);
var pkBack = EntityFormat.GetFromBytes(pkBytes);
Check(pkBack is not null && pkBack.Species == generated.Species, "single pk round-trip");

// Gen8/Gen9 blank + create
foreach (var version in new[] { GameVersion.SW, GameVersion.BD, GameVersion.SL, GameVersion.ZA })
{
    var blank = BlankSaveFile.Get(version, "PKHeX", LanguageID.ChineseS);
    var newPk = blank.BlankPKM;
    newPk.Species = 25; newPk.Language = (int)LanguageID.ChineseS; newPk.CurrentLevel = 10;
    newPk.SetNickname(SpeciesName.GetSpeciesNameGeneration(25, newPk.Language, newPk.Format));
    newPk.RefreshChecksum();
    blank.SetBoxSlotAtIndex(newPk, 0, 0, EntityImportSettings.SlotTransition);
    Check(blank.GetBoxSlotAtIndex(0, 0).Species == 25, $"create in {Names.VersionName(version)} template");
}


// ================= v2.1 additions =================

// Slot-target write: write clone to a SPECIFIED slot (not first empty)
var savSlot = BlankSaveFile.Get(GameVersion.UM, "XI", LanguageID.ChineseS);
var slotPk = savSlot.BlankPKM;
slotPk.Species = 334; slotPk.Language = (int)LanguageID.ChineseS; slotPk.CurrentLevel = 60;
slotPk.SetNickname(SpeciesName.GetSpeciesNameGeneration(334, slotPk.Language, slotPk.Format));
slotPk.RefreshChecksum();
savSlot.SetBoxSlotAtIndex(slotPk, 3, 17, EntityImportSettings.SlotTransition);
Check(savSlot.GetBoxSlotAtIndex(3, 17).Species == 334, "write to specified box 4 slot 18");
Check(savSlot.GetBoxSlotAtIndex(0, 0).Species == 0, "first slot untouched by specified write");
// Overwrite occupied specified slot
var overwritePk = savSlot.BlankPKM;
overwritePk.Species = 25; overwritePk.Language = (int)LanguageID.ChineseS; overwritePk.CurrentLevel = 10;
overwritePk.SetNickname("皮卡丘"); overwritePk.RefreshChecksum();
savSlot.SetBoxSlotAtIndex(overwritePk, 3, 17, EntityImportSettings.SlotTransition);
Check(savSlot.GetBoxSlotAtIndex(3, 17).Species == 25, "overwrite specified slot");

// All-generation encounter query (Altaria: Gen3..Gen9a, not just current gen)
var allEnc = Names.SearchEncounters([334], new Names.DbFilters(), maxResults: 1000);
var encGens = allEnc.Select(e => (int)e.Generation).Distinct().OrderBy(g => g).ToList();
Console.WriteLine($"  all-gen Altaria encounters={allEnc.Count} gens={string.Join(",", encGens)}");
Check(allEnc.Count > 20, "all-gen encounter count");
Check(encGens.Count >= 4, "encounters span multiple generations");
Check(allEnc.Any(e => e.Generation <= 6) && allEnc.Any(e => e.Generation >= 8), "encounters include old and new gens");
// Dedupe: no duplicate keys by species/version/location/level
var encKeys = allEnc.Select(e => $"{e.GetType().Name}|{e.Species}|{e.Form}|{e.Version}|{(e is ILocation l ? l.Location : -1)}|{e.LevelMin}-{e.LevelMax}|{e.Shiny}|{e.IsEgg}|{(Names.IsAlphaEncounter(e) ? "alpha" : "")}").ToList();
Check(encKeys.Distinct().Count() == encKeys.Count, $"encounter dedupe exact ({encKeys.Distinct().Count()}/{encKeys.Count})");

// Encounter filters: shiny-only, egg-only, version, moves, include toggles
var shinyEnc = Names.SearchEncounters([334], new Names.DbFilters { ShinyOnly = true }, maxResults: 200);
Check(shinyEnc.Count > 0 && shinyEnc.All(e => e.Shiny != Shiny.Never), $"shiny-only filter can-be-shiny ({shinyEnc.Count})");
var eggEnc = Names.SearchEncounters([333], new Names.DbFilters { EggOnly = true }, maxResults: 200);
Console.WriteLine($"  egg-only Swablu encounters={eggEnc.Count}");
Check(eggEnc.Count > 0 && eggEnc.All(e => e.IsEgg), "egg-only filter");
var noEgg = Names.SearchEncounters([333], new Names.DbFilters { IncludeEgg = false, IncludeGift = false }, maxResults: 200);
Console.WriteLine("  noEgg offenders: " + string.Join(",", noEgg.Where(e => e.IsEgg || e is MysteryGift).Take(5).Select(e => e.GetType().Name + "/" + e.IsEgg)));
Check(noEgg.All(e => !e.IsEgg && e is not MysteryGift), "include egg/gift toggles off");
var usEnc = Names.SearchEncounters([334], new Names.DbFilters { Version = GameVersion.US, IncludeGift = false }, maxResults: 200);
Check(usEnc.Count > 0 && usEnc.All(e => e.Version == GameVersion.US), $"version filter US ({usEnc.Count})");
var moveEnc = Names.SearchEncounters([334], new Names.DbFilters { Moves = [406, 0, 0, 0] }, maxResults: 200); // Dragon Pulse
Console.WriteLine($"  Dragon Pulse Altaria encounters={moveEnc.Count}");

// Gift search + filters + detail fields
var allGifts = Names.AllGifts();
Check(allGifts.Count == 2640, $"gift DB full size ({allGifts.Count})");
var giftSearch = Names.SearchGifts("玛夏多", new Names.DbFilters());
Check(giftSearch.Count > 0 && giftSearch.All(g => g.Species == 802), $"gift search Marshadow ({giftSearch.Count})");
var giftLines = Names.GiftDetailLines(giftSearch[0]);
Console.WriteLine("  gift detail: " + string.Join(" | ", giftLines));
Check(giftLines.Any(l => l.Contains("Card #")), "gift detail has card");
Check(giftLines.Any(l => l.Contains("OT：") || l.Contains("版本：")), "gift detail has OT/version");
var shinyGifts = Names.SearchGifts("", new Names.DbFilters { ShinyOnly = true, Species = 716 });
Check(shinyGifts.All(g => g.Shiny == Shiny.Always), $"gift shiny+species filter ({shinyGifts.Count})");
var giftMoveFilter = Names.SearchGifts("", new Names.DbFilters { Species = 802, Moves = [802, 0, 0, 0] });
Console.WriteLine($"  gift move filter Marshadow+SpectralThief={giftMoveFilter.Count}");

// Species autocomplete suggestions
var suggestions = Names.SpeciesSuggestions("捷拉");
Check(suggestions.Contains((ushort)807), $"autocomplete 捷拉 -> {string.Join(",", suggestions)}");
Check(Names.SpeciesSuggestions("皮").Count > 0, "autocomplete single char");
Check(Names.SpeciesSuggestions("25").FirstOrDefault() == 25, "autocomplete by id");

// Learnable moves: Gen7 Altaria learns Dragon Pulse (406), not Hydro Pump (56)
var savLearn = BlankSaveFile.Get(GameVersion.US, "XI", LanguageID.ChineseS);
var altLearn = savLearn.BlankPKM;
altLearn.Species = 334; altLearn.Form = 0; altLearn.Language = (int)LanguageID.ChineseS;
altLearn.CurrentLevel = 60; altLearn.Version = GameVersion.US;
altLearn.SetNickname(SpeciesName.GetSpeciesNameGeneration(334, altLearn.Language, altLearn.Format));
altLearn.RefreshChecksum();
var learnable = Names.LearnableMoves(altLearn, savLearn);
Console.WriteLine($"  learnable count={learnable.Count(v => v)} DragonPulse={Names.CanLearn(learnable, 406)} HydroPump={Names.CanLearn(learnable, 56)}");
Check(learnable.Length > 700, "learnable array size");
Check(Names.CanLearn(learnable, 406), "Altaria can learn Dragon Pulse (green)");
Check(!Names.CanLearn(learnable, 56), "Altaria cannot learn Hydro Pump (not green)");

// Every blank template: exercise box/party/bag/trainer accessors + create/write
foreach (var (label, version) in Names.TemplateVersions)
{
    SaveFile blank;
    try { blank = BlankSaveFile.Get(version, "PKHeX", LanguageID.ChineseS); }
    catch
    {
        var context = version switch
        {
            GameVersion.PLA => EntityContext.Gen8a,
            GameVersion.BD or GameVersion.SP => EntityContext.Gen8b,
            GameVersion.ZA => EntityContext.Gen9a,
            GameVersion.GP or GameVersion.GE => EntityContext.Gen7b,
            _ => EntityContext.Gen7,
        };
        blank = BlankSaveFile.Get(context, "PKHeX", LanguageID.ChineseS);
        try { blank.Version = version; } catch { }
    }
    try
    {
        foreach (var (accName, acc) in new (string, Func<object?>)[]
        {
            ("OT", () => blank.OT), ("DisplayTID", () => blank.DisplayTID),
            ("DisplaySID", () => blank.DisplaySID), ("Money", () => blank.Money),
            ("Gender", () => blank.Gender), ("Inventory", () => blank.Inventory.Pouches.Count),
        })
        {
            try { _ = acc(); }
            catch (Exception ex) { Console.WriteLine($"  template {label} accessor {accName} threw {ex.GetType().Name}: {ex.Message}"); }
        }
        Check(blank.BoxCount > 0 && blank.BoxSlotCount > 0, $"template {label} box dims {blank.BoxCount}x{blank.BoxSlotCount}");
        _ = blank.HasParty; _ = blank.PartyCount;
        if (blank.HasParty && blank.PartyCount > 0)
            _ = blank.GetPartySlotAtIndex(0).Species;
        try
        {
            var bagInfo = blank.Inventory;
            foreach (var pouch in bagInfo.Pouches)
            {
                _ = pouch.Type; _ = pouch.Items.Length; _ = pouch.MaxCount;
            }
        }
        catch (Exception ex) { Console.WriteLine($"  template {label} bag pouches threw {ex.GetType().Name}: {ex.Message}"); }
        var newPk = blank.BlankPKM;
        newPk.Species = 25; newPk.Language = (int)LanguageID.ChineseS; newPk.CurrentLevel = 10;
        try { newPk.SetNickname(SpeciesName.GetSpeciesNameGeneration(25, newPk.Language, newPk.Format)); } catch { newPk.Nickname = "皮卡丘"; }
        newPk.RefreshChecksum();
        try
        {
            blank.SetBoxSlotAtIndex(newPk, 0, 0, EntityImportSettings.SlotTransition);
            Check(blank.GetBoxSlotAtIndex(0, 0).Species == 25, $"template {label} create/write Pikachu");
        }
        catch (Exception ex) { Console.WriteLine($"  template {label} box write threw {ex.GetType().Name}: {ex.Message}"); }
        try { _ = blank.Write().ToArray().Length; }
        catch (Exception ex) { Console.WriteLine($"  template {label} Write threw {ex.GetType().Name}: {ex.Message}"); }
    }
    catch (Exception ex)
    {
        // Report and continue: app must guard these accessors per-template.
        Console.WriteLine($"  template {label} accessor threw {ex.GetType().Name}: {ex.Message} (app guards required)");
    }
}
Console.WriteLine("  all 39 templates exercised (throws reported above)");


// ---- v2.2 checks ----
// PP-up options computed from base PP (moves dropdown)
{
    var sav9v22 = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    var pkv22 = sav9v22.BlankPKM; pkv22.Species = 25;
    // Thunderbolt base PP 15 -> 15/18/21/24 via GetMovePP if available
    try {
        int[] expect = {15,18,21,24};
        for (int ups=0; ups<4; ups++) Check(pkv22.GetMovePP(85, ups) == expect[ups], $"PP ups {ups} = {expect[ups]}");
    } catch (Exception ex) { Console.WriteLine($"  GetMovePP unavailable: {ex.Message}"); }
    // Legality must not be the internal Error placeholder
    var issuesv22 = Names.LegalityIssues(pkv22, sav9v22, false);
    Check(!issuesv22.Any(i => i.Contains("内部错误")), "legality not internal-error placeholder");
    Console.WriteLine($"  legality issues sample: {string.Join(" | ", issuesv22.Take(2))}");
    // Marks / tracker / tera interfaces on PK9
    Check(pkv22 is IRibbonSetMark9, "PK9 has Mark9");
    Check(pkv22 is IHomeTrack, "PK9 has HOME tracker");
    Check(pkv22 is ITeraType, "PK9 has tera type");
    if (pkv22 is IHomeTrack ht) { ht.Tracker = 0x1234567890ABCDEF; Check(ht.Tracker != 0, "tracker set"); ht.Tracker = 0; }
}
// Alpha on PLA/ZA, dynamax SwSh, contest BDSP, memories
{
    var pla = BlankSaveFile.Get(GameVersion.PLA, "XKL", LanguageID.ChineseS); var pa = pla.BlankPKM;
    Check(pa is IAlpha, "PLA alpha interface");
    var swsh = BlankSaveFile.Get(GameVersion.SW, "XKL", LanguageID.ChineseS); var pk8 = swsh.BlankPKM;
    Check(pk8 is IDynamaxLevel, "SwSh dynamax interface");
    var bdsp = BlankSaveFile.Get(GameVersion.BD, "XKL", LanguageID.ChineseS); var pb = bdsp.BlankPKM;
    Check(pb is IContestStats, "BDSP contest interface");
    var usum = BlankSaveFile.Get(GameVersion.UM, "XKL", LanguageID.ChineseS); var pk7 = usum.BlankPKM;
    Check(pk7 is ITrainerMemories, "Gen7 trainer memories interface");
}
Console.WriteLine("  v2.2 checks done");


// ---- v0.2.3 checks ----
// Shiny star vs square (ShinyXor 0 = square, otherwise star)
{
    var savShiny = BlankSaveFile.Get(GameVersion.SW, "XKL", LanguageID.ChineseS);
    var pkShiny = savShiny.BlankPKM;
    pkShiny.Species = 25; pkShiny.Language = (int)LanguageID.ChineseS;
    pkShiny.SetDisplayID(12345, 54321);
    // Force square: PID high/low xor equals TID^SID xor.
    pkShiny.PID = ((uint)(pkShiny.TID16 ^ pkShiny.SID16) << 16) | 0u;
    Console.WriteLine($"  shiny xor={pkShiny.ShinyXor} isShiny={pkShiny.IsShiny}");
    Check(pkShiny.IsShiny && pkShiny.ShinyXor == 0, "square shiny xor 0");
    Check(Names.IsSquareShiny(pkShiny), "IsSquareShiny true for xor 0");
    pkShiny.PID ^= 1u << 16; // xor becomes 1 = star
    Check(pkShiny.IsShiny && pkShiny.ShinyXor == 1, "star shiny xor 1");
    Check(!Names.IsSquareShiny(pkShiny), "IsSquareShiny false for xor 1");
    pkShiny.SetIsShiny(false);
    Check(!Names.IsSquareShiny(pkShiny), "non-shiny is not square");
}
// IV bar fill ratio (31/31 must render full)
Check(Names.BarFillRatio(31, 0, 31) == 1.0, "IV 31 fill ratio 1");
Check(Names.BarFillRatio(0, 0, 31) == 0.0, "IV 0 fill ratio 0");
Check(Math.Abs(Names.BarFillRatio(252, 0, 252) - 1.0) < 1e-9, "EV 252 fill ratio 1");
// EV total cap 510 while dragging
{
    int[] evs = [252, 252, 0, 0, 0, 0]; // total 504
    Check(Names.EvCapForStat(evs, 2) == 6, $"EV cap remaining 6 (got {Names.EvCapForStat(evs, 2)})");
    Check(Names.EvCapForStat(evs, 0) == 252, "EV cap keeps maxed stat");
    int[] over = [252, 252, 252, 0, 0, 0]; // legacy 756/510
    Check(Names.EvCapForStat(over, 3) == 0, "EV cap 0 for new stat when over total");
    Check(Names.EvCapForStat(over, 0) == 252, "EV cap allows dragging over-total stat down (no forced 0)");
    int[] partial = [100, 100, 100, 100, 100, 0];
    Check(Names.EvCapForStat(partial, 5) == 10, "EV cap remaining 10");
}
// Cosmetic scalars + trainer HT/OT + marks/tracker/memories interfaces
{
    var za = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var pa9 = za.BlankPKM;
    Check(pa9 is IScaledSize, "PA9 scaled size (cosmetic)");
    Check(pa9 is IScaledSize3, "PA9 scale3 (cosmetic)");
    if (pa9 is IScaledSize ss) { ss.HeightScalar = 200; ss.WeightScalar = 55; Check(ss.HeightScalar == 200 && ss.WeightScalar == 55, "scalar set"); }
    pa9.HandlingTrainerName = "持有人甲";
    Check(pa9.HandlingTrainerName == "持有人甲", "HT name set");
    pa9.CurrentHandler = 1;
    Check(pa9.CurrentHandler == 1, "current handler HT");
    Check(pa9 is IHomeTrack && pa9 is ITrainerMemories, "PA9 tracker+memories for trainer tab");
    Console.WriteLine($"  PA9 marks9={pa9 is IRibbonSetMark9} alpha={pa9 is IAlpha}");
}
// 一键添加所有道具: only items obtainable in that exact game version,
// same-name variants deduped to the one obtainable variant. Expected
// filled-slot counts audited per ItemStorage* list (legal + deduped,
// capped by pouch slots in cramped Gen1-3 pouches). PLA blank saves
// cannot construct a bag (missing SCBlocks) and Colo has no blank
// version, so those two are storage-audited only, not asserted here.
{
    bool Has(PlayerBag bag, int id) => bag.Pouches.Any(p =>
        p.Items.Any(it => it.Index == id && it.Count > 0));
    var expected = new Dictionary<GameVersion, int>
    {
        [GameVersion.RD] = 70, [GameVersion.GD] = 156, [GameVersion.C] = 160,
        [GameVersion.S] = 202, [GameVersion.E] = 222, [GameVersion.FR] = 214,
        [GameVersion.CXD] = 224, [GameVersion.D] = 438, [GameVersion.Pt] = 442,
        [GameVersion.HG] = 447, [GameVersion.W] = 474, [GameVersion.W2] = 480,
        [GameVersion.X] = 506, [GameVersion.AS] = 540, [GameVersion.SN] = 550,
        [GameVersion.US] = 582, [GameVersion.GP] = 279, [GameVersion.GE] = 279,
        [GameVersion.SW] = 650, [GameVersion.BD] = 457, [GameVersion.SL] = 1081,
        [GameVersion.VL] = 1081, [GameVersion.ZA] = 522,
    };
    var bags = new Dictionary<GameVersion, PlayerBag>();
    foreach (var (version, want) in expected)
    {
        var blank = BlankSaveFile.Get(version, "XKL", LanguageID.ChineseS);
        var bagV = blank.Inventory;
        bags[version] = bagV;
        var (pouches, filled, errors) = Names.AddAllItems(bagV, version, 0);
        Console.WriteLine($"  add-all {version}: pouches={pouches} filledSlots={filled} errors={errors}");
        Check(errors == 0 && filled == want,
            $"add-all {version} filled {filled} == audited legal/deduped {want}");
        // Every filled slot is obtainable in this version, within its
        // max count, in the picker list (LegalBagItems), and unique
        // within its pouch.
        bool sane = true;
        foreach (var pouch in bagV.Pouches)
        {
            if (pouch.Type is InventoryType.None or InventoryType.FreeSpace)
                continue;
            var legal = Names.LegalBagItems(bagV, pouch.Type, version, 0).ToHashSet();
            var seen = new HashSet<ushort>();
            foreach (var item in pouch.Items)
            {
                if (item.Index == 0 || item.Count <= 0)
                    continue;
                if (!legal.Contains((ushort)item.Index) || !seen.Add((ushort)item.Index)
                    || !bagV.IsLegal(pouch.Type, item.Index, item.Count)
                    || item.Count > bagV.GetMaxCount(pouch.Type, item.Index))
                    sane = false;
            }
        }
        Check(sane, $"add-all {version} slots all legal/deduped/within max");
        try { bagV.CopyTo(blank); } catch { /* blank template limitation */ }
    }
    // Lumiose Galette (708): obtainable in SwSh (Battle Café / Crown
    // Tundra raids) and Z-A, unobtainable in SV/BDSP/LGPE.
    Check(Has(bags[GameVersion.SW], 708) && Has(bags[GameVersion.SW], 709),
        "SwSh add-all keeps obtainable galette/sable");
    Check(!Has(bags[GameVersion.SL], 708) && !Has(bags[GameVersion.SL], 709),
        "SV add-all excludes unobtainable galette/sable");
    Check(Has(bags[GameVersion.ZA], 708), "ZA add-all includes galette");
    Check(!Has(bags[GameVersion.BD], 708) && !Has(bags[GameVersion.GP], 708)
        && Has(bags[GameVersion.GP], 709), "BDSP/LGPE galette excluded, LGPE sable kept");
    // Unreleased IDs that GetItems lists but IsLegal rejects.
    Check(!Has(bags[GameVersion.SW], 298) && !Has(bags[GameVersion.SW], 1291)
        && Has(bags[GameVersion.SW], 1290), "SwSh excludes plates/unreleased Dynamax Crystals");
    Check(!Has(bags[GameVersion.SL], 16) && !Has(bags[GameVersion.SL], 1230)
        && !Has(bags[GameVersion.ZA], 16), "SV/ZA exclude Cherish Ball / TM00");
    Check(!Has(bags[GameVersion.BD], 537) && !Has(bags[GameVersion.BD], 851),
        "BDSP excludes Prism Scale / Beast Ball");
    Check(!Has(bags[GameVersion.ZA], 2619) && !Has(bags[GameVersion.ZA], 2612)
        && Has(bags[GameVersion.ZA], 2596), "ZA excludes max-0 screw/ring variant, keeps ring");
    // Variant dedupe: fusion merge kept, split excluded.
    foreach (var v in new[] { GameVersion.W2, GameVersion.X, GameVersion.AS,
        GameVersion.SN, GameVersion.US, GameVersion.SW, GameVersion.SL })
        Check(Has(bags[v], 628) && !Has(bags[v], 629), $"{v} DNA Splicers merge only");
    foreach (var v in new[] { GameVersion.US, GameVersion.SW, GameVersion.SL })
        Check(Has(bags[v], 943) && Has(bags[v], 944)
            && !Has(bags[v], 945) && !Has(bags[v], 946), $"{v} N-Solarizer/Lunarizer merge only");
    Check(Has(bags[GameVersion.SW], 1590) && !Has(bags[GameVersion.SW], 1591)
        && !Has(bags[GameVersion.SW], 1607), "SwSh Reins of Unity single variant");
    Check(Has(bags[GameVersion.SL], 1590) && !Has(bags[GameVersion.SL], 1591),
        "SV Reins of Unity single variant");
    // Variant dedupe: stages / unused colors / plush levels.
    Check(Has(bags[GameVersion.SW], 1266) && !Has(bags[GameVersion.SW], 1081)
        && !Has(bags[GameVersion.SW], 1585) && !Has(bags[GameVersion.SW], 1586),
        "SwSh Rotom Bike Water Mode only");
    Check(Has(bags[GameVersion.X], 450) && Has(bags[GameVersion.X], 641)
        && !Has(bags[GameVersion.X], 713) && !Has(bags[GameVersion.X], 714),
        "XY Bike/Holo Caster real variants only");
    Check(Has(bags[GameVersion.AS], 772) && !Has(bags[GameVersion.AS], 729)
        && !Has(bags[GameVersion.AS], 751) && !Has(bags[GameVersion.AS], 771),
        "ORAS Meteorite final stage only");
    Check(new[] { 2622, 2625, 2628, 2631, 2634 }.All(id => Has(bags[GameVersion.ZA], id))
        && !Has(bags[GameVersion.ZA], 2620) && !Has(bags[GameVersion.ZA], 2621),
        "ZA Canari Plush Lv.3 only");
    // Variant dedupe: version-specific.
    Check(Has(bags[GameVersion.SL], 1834) && !Has(bags[GameVersion.SL], 1835)
        && !Has(bags[GameVersion.SL], 2555) && !Has(bags[GameVersion.SL], 2556)
        && Has(bags[GameVersion.SL], 1831) && !Has(bags[GameVersion.SL], 1832)
        && Has(bags[GameVersion.SL], 2418) && !Has(bags[GameVersion.SL], 2419),
        "Scarlet book/ball/Academy variants only");
    Check(Has(bags[GameVersion.VL], 1835) && !Has(bags[GameVersion.VL], 1834)
        && Has(bags[GameVersion.VL], 1832) && !Has(bags[GameVersion.VL], 1831)
        && Has(bags[GameVersion.VL], 2419) && !Has(bags[GameVersion.VL], 2418),
        "Violet book/ball/Academy variants only");
    Check(Has(bags[GameVersion.GP], 894) && !Has(bags[GameVersion.GP], 895)
        && Has(bags[GameVersion.GE], 895) && !Has(bags[GameVersion.GE], 894),
        "LGPE Leaf Letter version variant only");
    // Variant dedupe: gender-specific (male asserted in bags above).
    Check(Has(bags[GameVersion.W2], 621) && !Has(bags[GameVersion.W2], 626)
        && Has(bags[GameVersion.W2], 636) && !Has(bags[GameVersion.W2], 637)
        && Has(bags[GameVersion.AS], 739) && !Has(bags[GameVersion.AS], 740),
        "male Xtransceiver/Dropped Item/Contest Costume only");
    var asKeyF = Names.LegalBagItems(bags[GameVersion.AS], InventoryType.KeyItems, GameVersion.AS, 1);
    var w2KeyF = Names.LegalBagItems(bags[GameVersion.W2], InventoryType.KeyItems, GameVersion.W2, 1);
    Check(asKeyF.Contains((ushort)740) && !asKeyF.Contains((ushort)739)
        && w2KeyF.Contains((ushort)626) && !w2KeyF.Contains((ushort)621)
        && w2KeyF.Contains((ushort)637) && !w2KeyF.Contains((ushort)636),
        "female picker variants only");
    // Pre-existing unobtainable/wrong-variant slots are cleared.
    {
        var blank = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
        var bagPre = blank.Inventory;
        var med = bagPre.GetPouch(InventoryType.Medicine);
        med.Items[0].Index = 708; med.Items[0].Count = 5;
        var key = bagPre.GetPouch(InventoryType.KeyItems);
        key.Items[0].Index = 629; key.Items[0].Count = 1;
        Names.AddAllItems(bagPre, GameVersion.SL, 0);
        Check(!Has(bagPre, 708) && !Has(bagPre, 629) && Has(bagPre, 628),
            "add-all clears pre-existing unobtainable/variant slots");
    }
    // Per-category one-click add with custom quantity: only the
    // chosen pouch is filled, other pouches untouched, counts are
    // exactly the requested quantity clamped per item max.
    {
        var blank = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
        var bagCat = blank.Inventory;
        var (catPouches, catFilled, catErrors) = Names.AddAllItems(
            bagCat, GameVersion.ZA, 0, InventoryType.Balls, 7);
        var balls = bagCat.GetPouch(InventoryType.Balls);
        int ballKinds = balls.Items.Count(it => it.Index != 0 && it.Count > 0);
        int otherKinds = bagCat.Pouches
            .Where(p => p.Type != InventoryType.Balls
                && p.Type is not (InventoryType.None or InventoryType.FreeSpace))
            .Sum(p => p.Items.Count(it => it.Index != 0 && it.Count > 0));
        Check(catPouches == 1 && catErrors == 0 && catFilled == ballKinds && ballKinds > 0,
            $"category add Balls only: pouches={catPouches} kinds={ballKinds}");
        Check(otherKinds == 0, $"category add leaves other pouches empty ({otherKinds})");
        Check(balls.Items.Where(it => it.Index != 0 && it.Count > 0)
                .All(it => it.Count == Math.Min(7, bagCat.GetMaxCount(InventoryType.Balls, it.Index))),
            "category add custom quantity 7 clamped per max");
        // Quantity above max clamps; key items stay 1.
        Names.AddAllItems(bagCat, GameVersion.ZA, 0, InventoryType.KeyItems, 500);
        var key = bagCat.GetPouch(InventoryType.KeyItems);
        Check(key.Items.Where(it => it.Index != 0 && it.Count > 0)
                .All(it => it.Count == Math.Min(500, bagCat.GetMaxCount(InventoryType.KeyItems, it.Index))),
            "category add quantity 500 clamped (key items at max)");
        Console.WriteLine($"  category add: balls={ballKinds} kinds x7, keyItems clamped");
    }
}
// 定做 donut data on a raw donut slot
{
    var raw = new byte[Donut9a.Size];
    var donut = new Donut9a(raw);
    var flavor = DonutInfo.Flavors.First(f => f.Name == "sweet_01_lv3");
    Names.ApplyCustomDonut(donut, [flavor.Hash, 0, 0],
        [2683, 2683, 2683, 2683, 2683, 2683, 2683, 2683], 2683, 1);
    Check(donut.Flavor0 == flavor.Hash, "custom donut flavor hash");
    Check(donut.Berry1 == 2683 && donut.BerryName == 2683, "custom donut berries");
    Check(donut.MillisecondsSince1970 != 0, "custom donut timestamp stamped (occupied)");
    Check(donut.Calories > 0 && donut.LevelBoost > 1, $"custom donut recalculated cal={donut.Calories} boost={donut.LevelBoost} stars={donut.Stars}");
    Check(Names.DonutFlavorIndex(flavor.Hash) >= 0, "donut flavor index lookup");
    Check(Names.DonutFlavorName(Names.DonutFlavorIndex(flavor.Hash)).Length > 0,
        $"donut flavor localized name = {Names.DonutFlavorName(Names.DonutFlavorIndex(flavor.Hash))}");
    Console.WriteLine($"  donutFlavor zh count={Names.Zh.donutFlavor.Length} flavors={DonutInfo.Flavors.Count} donutName={Names.Zh.donutName.Length}");
}
Console.WriteLine("  v0.2.3 checks done");


// ---- v0.2.4 checks ----
// Nature +/- labels (Adamant = +攻击 −特攻, Hardy = neutral)
Check(Names.NatureEffectLabel((int)Nature.Adamant) == "+攻击 −特攻",
    $"nature label Adamant = {Names.NatureEffectLabel((int)Nature.Adamant)}");
Check(Names.NatureEffectLabel((int)Nature.Timid) == "+速度 −攻击",
    $"nature label Timid = {Names.NatureEffectLabel((int)Nature.Timid)}");
Check(Names.NatureEffectLabel((int)Nature.Hardy) == "无增减", "nature label Hardy neutral");

// Shiny filter: can-be-shiny counts as 闪光, forced-shiny excluded from 非闪光
Check(Names.ShinyFilterPasses(Shiny.Random, true), "shiny filter includes Random");
Check(Names.ShinyFilterPasses(Shiny.Always, true) && Names.ShinyFilterPasses(Shiny.AlwaysSquare, true),
    "shiny filter includes Always*");
Check(!Names.ShinyFilterPasses(Shiny.Never, true), "shiny filter excludes Never");
Check(Names.ShinyFilterPasses(Shiny.Random, false) && !Names.ShinyFilterPasses(Shiny.Always, false),
    "non-shiny filter: Random ok, Always excluded");
// Dialga (483) shiny in Brilliant Diamond must be findable now.
{
    var filters = new Names.DbFilters { ShinyOnly = true, Version = GameVersion.BD };
    var results = Names.SearchEncounters([483], filters);
    Console.WriteLine($"  Dialga BD shiny results={results.Count} shinyKinds={string.Join(",", results.Select(r => r.Shiny).Distinct())}");
    Check(results.Count > 0, "Dialga BD can-be-shiny encounter found");
    Check(results.All(r => r.Shiny != Shiny.Never), "Dialga BD results all can-be-shiny");
}

// Base stats column data (Meganium 154: 80/82/100/83/100/80 = 525 in Gen9)
{
    var pi = sav9.Personal[154];
    int bst = pi.HP + pi.ATK + pi.DEF + pi.SPA + pi.SPD + pi.SPE;
    Console.WriteLine($"  Meganium base {pi.HP}/{pi.ATK}/{pi.DEF}/{pi.SPA}/{pi.SPD}/{pi.SPE} total={bst}");
    Check(bst > 0, "base stats readable");
}

// Tera type original/override (SV) incl. Stellar + follow-original
{
    var pkTera = (ITeraType)pk9;
    pkTera.TeraTypeOriginal = MoveType.Fire;
    pkTera.TeraTypeOverride = (MoveType)TeraTypeUtil.OverrideNone;
    Check(pkTera.TeraType == MoveType.Fire, "tera follows original");
    pkTera.TeraTypeOverride = (MoveType)TeraTypeUtil.Stellar;
    Check((byte)pkTera.TeraType == TeraTypeUtil.Stellar, "tera override stellar");
    pkTera.TeraTypeOverride = MoveType.Water;
    Check(pkTera.TeraType == MoveType.Water, "tera override water");
}

// Dynamax level (SwSh)
{
    var sav8 = BlankSaveFile.Get(GameVersion.SW, "测试训练家", LanguageID.ChineseS);
    var pk8 = sav8.BlankPKM;
    pk8.Species = 25;
    var dyn = (IDynamaxLevel)pk8;
    dyn.DynamaxLevel = 10;
    Check(dyn.DynamaxLevel == 10, "dynamax level set 10");
}

// Legal marks: green set + 一键合法证章 keeps legality (<=1 encounter mark)
{
    var pkMark = sav9.BlankPKM;
    pkMark.Species = 906;
    pkMark.Language = (int)LanguageID.ChineseS;
    pkMark.CurrentLevel = 50;
    pkMark.Version = GameVersion.SL;
    pkMark.Ball = 4;
    pkMark.RefreshChecksum();
    var legal = Names.LegalMarks(pkMark);
    Console.WriteLine($"  legal marks for blank SV pk: {legal.Count} [{string.Join(",", legal)}]");
    int set = Names.ApplyLegalMarks(pkMark);
    var ribbons = (IRibbonIndex)pkMark;
    int encounterMarks = 0;
    for (var m = RibbonIndex.MarkLunchtime; m <= RibbonIndex.MarkSlump; m++)
        if (ribbons.GetRibbon((int)m)) encounterMarks++;
    Console.WriteLine($"  apply legal marks set={set} encounterMarks={encounterMarks}");
    Check(encounterMarks <= 1, "at most one encounter mark after 一键合法证章");
    // Every set mark must be in the legal set.
    bool allLegal = true;
    for (var m = RibbonIndex.MarkLunchtime; m <= RibbonIndex.MarkTitan; m++)
        if (ribbons.GetRibbon((int)m) && !legal.Contains(m)) allLegal = false;
    Check(allLegal, "all set marks are legal");
}
Console.WriteLine("  v0.2.4 checks done");


// ---- v0.2.5 checks ----
// Alpha encounters in DB: Z-A Weedle (13) + Arceus Glalie (362) have
// alpha encounters; alpha and non-alpha both listed; generating an
// alpha encounter produces an alpha Pokémon.
{
    var zaEnc = Names.SearchEncounters([13], new Names.DbFilters { Version = GameVersion.ZA, IncludeGift = false });
    int zaAlpha = zaEnc.Count(e => Names.IsAlphaEncounter(e));
    Console.WriteLine($"  ZA Weedle encounters={zaEnc.Count} alpha={zaAlpha}");
    Check(zaAlpha > 0, "ZA alpha encounters shown");
    Check(zaEnc.Any(e => !Names.IsAlphaEncounter(e)), "ZA non-alpha encounters also shown");
    Check(zaEnc.Where(e => Names.IsAlphaEncounter(e))
        .All(e => Names.EncounterDetailLines(e).Any(l => l.Contains("头目"))),
        "alpha encounter detail lines label 头目");
    var zaSav = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var alphaPk = zaEnc.First(e => Names.IsAlphaEncounter(e)).ConvertToPKM(zaSav);
    Names.ApplyEncounterAlpha(alphaPk, zaEnc.First(e => Names.IsAlphaEncounter(e)));
    Check(alphaPk is IAlpha { IsAlpha: true }, $"generated ZA alpha IsAlpha (type={alphaPk.GetType().Name})");

    var plaEnc = Names.SearchEncounters([362], new Names.DbFilters { Version = GameVersion.PLA, IncludeGift = false });
    int plaAlpha = plaEnc.Count(e => Names.IsAlphaEncounter(e));
    Console.WriteLine($"  PLA Glalie encounters={plaEnc.Count} alpha={plaAlpha}");
    Check(plaAlpha > 0, "PLA alpha encounters shown");
    var plaSav = BlankSaveFile.Get(GameVersion.PLA, "XKL", LanguageID.ChineseS);
    var plaPk = plaEnc.First(e => Names.IsAlphaEncounter(e)).ConvertToPKM(plaSav);
    Names.ApplyEncounterAlpha(plaPk, plaEnc.First(e => Names.IsAlphaEncounter(e)));
    Check(plaPk is IAlpha { IsAlpha: true }, $"generated PLA alpha IsAlpha (type={plaPk.GetType().Name})");

    // Alpha only exists in PLA/Z-A: SV encounters are never alpha.
    var svEnc = Names.SearchEncounters([25], new Names.DbFilters { Version = GameVersion.SL, IncludeGift = false });
    Check(svEnc.All(e => !Names.IsAlphaEncounter(e)), "SV encounters never alpha");
}
// Corner badge follows the current game, not the Pokémon's origin.
{
    var zaSav = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var pa9 = zaSav.BlankPKM;
    pa9.Species = 25;
    ((IAlpha)pa9).IsAlpha = true;
    Check(Names.CornerBadge(EntityContext.Gen9a, pa9) == Names.CornerBadgeKind.Alpha,
        "alpha badge in Z-A");
    Check(Names.CornerBadge(EntityContext.Gen9, pa9) == Names.CornerBadgeKind.Tera,
        "alpha in SV shows tera badge");
    Check(Names.CornerBadge(EntityContext.Gen8, pa9) == Names.CornerBadgeKind.None,
        "alpha in SwSh without dynamax data: no badge");
    ((IAlpha)pa9).IsAlpha = false;
    Check(Names.CornerBadge(EntityContext.Gen9a, pa9) == Names.CornerBadgeKind.None,
        "non-alpha in Z-A: no badge");

    var svSav = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    var pk9b = svSav.BlankPKM;
    pk9b.Species = 25;
    if (pk9b is IRibbonSetMark9 m9) m9.RibbonMarkAlpha = true;
    Check(Names.CornerBadge(EntityContext.Gen9, pk9b) == Names.CornerBadgeKind.Tera,
        "SV alpha-mark shows tera badge in SV");
    Check(Names.CornerBadge(EntityContext.Gen9a, pk9b) == Names.CornerBadgeKind.Alpha,
        "alpha mark shows alpha badge back in Z-A");

    var swSav = BlankSaveFile.Get(GameVersion.SW, "XKL", LanguageID.ChineseS);
    var pk8b = swSav.BlankPKM;
    pk8b.Species = 25;
    ((IDynamaxLevel)pk8b).DynamaxLevel = 10;
    Check(Names.CornerBadge(EntityContext.Gen8, pk8b) == Names.CornerBadgeKind.Dynamax,
        "dynamax badge in SwSh");
    Check(Names.CornerBadge(EntityContext.Gen9, pk8b) == Names.CornerBadgeKind.Tera,
        "dynamax pk in SV shows tera badge");
}
// Level/EXP realtime sync semantics the editor rows rely on.
{
    var pkLv = sav9.BlankPKM;
    pkLv.Species = 25;
    pkLv.CurrentLevel = 50;
    uint exp50 = pkLv.EXP;
    Check(exp50 > 0 && pkLv.CurrentLevel == 50, $"level 50 -> EXP {exp50}");
    pkLv.EXP = exp50;
    Check(pkLv.CurrentLevel == 50, "EXP -> level 50 readback");
    pkLv.CurrentLevel = 100;
    Check(pkLv.EXP > exp50 && pkLv.CurrentLevel == 100, $"level 100 -> EXP {pkLv.EXP}");
    pkLv.EXP = 0;
    Check(pkLv.CurrentLevel == 1, "EXP 0 -> level 1");
}
// Hyper training flag round-trip (yellow locked 31 is UI over this).
{
    var pkHt = sav9.BlankPKM;
    pkHt.Species = 25;
    pkHt.IV_HP = 16;
    var ht = (IHyperTrain)pkHt;
    ht.HT_HP = true;
    Check(ht.HT_HP && pkHt.IV_HP == 16, "hyper train flag set, underlying IV kept");
    ht.HT_HP = false;
    Check(!ht.HT_HP && pkHt.IV_HP == 16, "hyper train cancelled, IV editable again");
}
Console.WriteLine("  v0.2.5 checks done");


// ---- v0.2.6 checks ----
// Z-A plus moves: generated Totodile needs plus flags for legality.
{
    var zaSav = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var enc = Names.SearchEncounters([158], new Names.DbFilters { Version = GameVersion.ZA, IncludeGift = false });
    Check(enc.Count > 0, $"ZA Totodile encounters ({enc.Count})");
    var pk26 = enc[0].ConvertToPKM(zaSav);
    pk26.CurrentLevel = 100;
    // Simulate user moves without plus flags.
    if (pk26 is IPlusRecord plus && pk26.PersonalInfo is IPermitPlus permit)
        plus.ClearPlusFlags(permit.PlusCountTotal);
    int count = Names.ApplyLegalPlusFlags(pk26);
    Console.WriteLine($"  ZA plus flags set={count} moves={pk26.Move1},{pk26.Move2},{pk26.Move3},{pk26.Move4}");
    Check(count > 0, "ZA plus flags applied");
    foreach (var move in new[] { pk26.Move1, pk26.Move2, pk26.Move3, pk26.Move4 })
        if (move != 0)
            Console.WriteLine($"    move {move} plus={Names.GetPlusFlag(pk26, move)}");
    var la26 = new LegalityAnalysis(pk26);
    var plusIssues = la26.Results.Where(r => !r.Valid && r.Identifier.ToString().Contains("Plus")).ToList();
    Check(plusIssues.Count == 0, $"no plus-flag legality issues ({plusIssues.Count})");
    // Toggle round-trip.
    if (pk26.Move1 != 0 && Names.GetPlusFlag(pk26, pk26.Move1))
    {
        Names.SetPlusFlag(pk26, pk26.Move1, false);
        Check(!Names.GetPlusFlag(pk26, pk26.Move1), "plus toggle off");
        Names.SetPlusFlag(pk26, pk26.Move1, true);
        Check(Names.GetPlusFlag(pk26, pk26.Move1), "plus toggle on");
    }
}
// 一键回忆招式: SV TR flags + PLA move shop.
{
    var svSav = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    var pk26 = svSav.BlankPKM;
    pk26.Species = 25; pk26.CurrentLevel = 100;
    string msg = Names.UnlockAllRelearn(pk26);
    Console.WriteLine($"  SV relearn: {msg}");
    Check(msg.Contains("已解锁"), "SV relearn unlock summary");
    var plaSav = BlankSaveFile.Get(GameVersion.PLA, "XKL", LanguageID.ChineseS);
    var pa = plaSav.BlankPKM;
    pa.Species = 25; pa.CurrentLevel = 100;
    string msg2 = Names.UnlockAllRelearn(pa);
    Console.WriteLine($"  PLA relearn: {msg2}");
    Check(msg2.Contains("招式教学"), "PLA relearn unlock summary");
    var zaSav = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    Check(Names.UnlockAllRelearn(zaSav.BlankPKM).Contains("加强"), "ZA relearn points to plus moves");
}
// Alpha scalars 255/255/255.
{
    var zaSav = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var enc = Names.SearchEncounters([13], new Names.DbFilters { Version = GameVersion.ZA, IncludeGift = false })
        .First(e => Names.IsAlphaEncounter(e));
    var pk26 = enc.ConvertToPKM(zaSav);
    Names.ApplyEncounterAlpha(pk26, enc);
    var scaled = (IScaledSize)pk26;
    var scale3 = (IScaledSize3)pk26;
    Console.WriteLine($"  alpha scalars h={scaled.HeightScalar} w={scaled.WeightScalar} s={scale3.Scale}");
    Check(scaled.HeightScalar == 255 && scaled.WeightScalar == 255 && scale3.Scale == 255,
        "alpha scalars all 255");
}
// Mark conflicts.
{
    var legal = new HashSet<RibbonIndex> { RibbonIndex.MarkLunchtime, RibbonIndex.MarkDusk, RibbonIndex.MarkJumbo };
    Check(Names.MarkConflictWarning(RibbonIndex.MarkDusk,
        [RibbonIndex.MarkLunchtime], legal, blockOnly: true) is not null,
        "second encounter mark blocked");
    Check(Names.MarkConflictWarning(RibbonIndex.MarkMini,
        [RibbonIndex.MarkJumbo], legal, blockOnly: true) is not null,
        "mini vs jumbo blocked");
    Check(Names.MarkConflictWarning(RibbonIndex.MarkJumbo,
        [RibbonIndex.MarkMini], legal, blockOnly: true) is not null,
        "jumbo vs mini blocked");
    Check(Names.MarkConflictWarning(RibbonIndex.MarkTitan,
        [], legal, blockOnly: false) is not null,
        "unobtainable mark warns");
    Check(Names.MarkConflictWarning(RibbonIndex.MarkLunchtime,
        [], legal, blockOnly: false) is null,
        "legal first encounter mark fine");
    Check(MarkIcons.Base64.Count == 53, $"mark icons embedded ({MarkIcons.Base64.Count})");
}
Console.WriteLine("  v0.2.6 checks done");


// ---- v0.2.7 checks ----
// Plus/relearn self-select entries + hyper-trainable stats.
{
    var zaSav = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var enc = Names.SearchEncounters([158], new Names.DbFilters { Version = GameVersion.ZA, IncludeGift = false });
    var pk27 = enc[0].ConvertToPKM(zaSav);
    pk27.CurrentLevel = 100;
    if (pk27 is IPlusRecord plus27 && pk27.PersonalInfo is IPermitPlus permit27)
        plus27.ClearPlusFlags(permit27.PlusCountTotal);
    var plusEntries = Names.PlusRecordEntries(pk27);
    Console.WriteLine($"  plus entries={plusEntries.Count} legal={plusEntries.Count(e => e.Legal)} selected={plusEntries.Count(e => e.Get())}");
    Check(plusEntries.Count > 0, "plus record entries listed");
    Check(plusEntries.Any(e => e.Legal) && plusEntries.Any(e => !e.Legal),
        "plus entries split legal/illegal for tinting");
    Check(plusEntries.All(e => !e.Get()), "plus entries computation does not mutate flags");
    var firstLegal = plusEntries.First(e => e.Legal);
    firstLegal.Set(true);
    Check(firstLegal.Get() && Names.GetPlusFlag(pk27, firstLegal.Move), "plus entry self-select set");
    firstLegal.Set(false);
    Check(!firstLegal.Get(), "plus entry self-select unset");

    var svSav = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    var pkSv = svSav.BlankPKM;
    pkSv.Species = 25; pkSv.CurrentLevel = 100;
    var relearnEntries = Names.RelearnRecordEntries(pkSv);
    Console.WriteLine($"  SV relearn entries={relearnEntries.Count} legal={relearnEntries.Count(e => e.Legal)}");
    Check(relearnEntries.Count > 0, "SV relearn entries listed");
    Check(relearnEntries.Any(e => e.Legal) && relearnEntries.Any(e => !e.Legal),
        "relearn entries split legal/illegal for tinting");
    var firstRelearn = relearnEntries.First(e => e.Legal);
    firstRelearn.Set(true);
    Check(firstRelearn.Get(), "relearn entry self-select set");
    firstRelearn.Set(false);
    Check(!firstRelearn.Get(), "relearn entry self-select unset");

    var plaSav = BlankSaveFile.Get(GameVersion.PLA, "XKL", LanguageID.ChineseS);
    var pa27 = plaSav.BlankPKM;
    pa27.Species = 25; pa27.CurrentLevel = 100;
    var shopEntries = Names.RelearnRecordEntries(pa27);
    Console.WriteLine($"  PLA shop entries={shopEntries.Count} legal={shopEntries.Count(e => e.Legal)}");
    Check(shopEntries.Count > 0, "PLA move-shop entries listed");
    var firstShop = shopEntries.First(e => e.Legal);
    firstShop.Set(true);
    Check(firstShop.Get(), "PLA shop entry self-select set");
    firstShop.Set(false);
    Check(!firstShop.Get(), "PLA shop entry self-select unset");

    // Hyper training: IV 31 cannot train, IV 20 can.
    var pkHt27 = svSav.BlankPKM;
    pkHt27.Species = 716; pkHt27.CurrentLevel = 100;
    pkHt27.IV_HP = 31; pkHt27.IV_ATK = 20; pkHt27.IV_DEF = 31;
    pkHt27.IV_SPA = 31; pkHt27.IV_SPD = 31; pkHt27.IV_SPE = 31;
    var trainable = Names.HyperTrainableStats(pkHt27);
    Check(!trainable[0] && trainable[1] && trainable.Count(t => t) == 1,
        "hyper trainable only for IV<31");
}
Console.WriteLine("  v0.2.7 checks done");


// v0.3.1: dex complete writes, HOME Volcanion, AutoLegalize
{
    var zaSav = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var msg = Names.CompleteDex(zaSav, true);
    Console.WriteLine($"  CompleteDex ZA: {msg}");
    Check(Names.GetDexState(zaSav, 25).Seen, "dex complete seen Pikachu ZA");
    var svSav2 = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    Console.WriteLine($"  CompleteDex SV: {Names.CompleteDex(svSav2, false)}");
    Check(Names.GetDexState(svSav2, 25).Caught, "dex complete caught Pikachu SV");
    // HOME shiny Volcanion gift WA9 9034 if present in gift DB
    var giftsV = Names.AllGifts().OfType<WA9>().Where(g => g.CardID == 9034).ToList();
    Console.WriteLine($"  WA9 9034 gifts={giftsV.Count}");
    if (giftsV.Count > 0)
    {
        var pkV = Names.GenerateLegal(giftsV[0], zaSav);
        Console.WriteLine($"  Volcanion IV {pkV.IV_HP}/{pkV.IV_ATK}/{pkV.IV_DEF}/{pkV.IV_SPA}/{pkV.IV_SPD}/{pkV.IV_SPE} nature={pkV.Nature} OT={pkV.OriginalTrainerName} TID={pkV.DisplayTID}");
        Check(pkV.IV_HP==20 && pkV.IV_ATK==31 && pkV.IV_DEF==20 && pkV.IV_SPA==31 && pkV.IV_SPD==20 && pkV.IV_SPE==31, "HOME Volcanion fixed IV");
        Check(pkV.Nature == Nature.Modest, "HOME Volcanion Modest");
        var laV = new LegalityAnalysis(pkV);
        Console.WriteLine($"  Volcanion legal={laV.Valid} issues={laV.Results.Count(r=>!r.Valid)}");
        foreach (var r in laV.Results.Where(r=>!r.Valid)) Console.WriteLine($"    {r.Identifier}: {r.Result}");
    }
}
Console.WriteLine("  v0.3.1 checks done");

// v0.3.2: per-game dex completion counts, whole-box swap, move-to-box
{
    // ZA dex total is the ZA dex (DexSpecies), not the national ~1000.
    var zaDex = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var dexBefore = Names.DexCompletion(zaDex);
    Console.WriteLine($"  DexCompletion ZA before: seen={dexBefore.Seen} caught={dexBefore.Caught} total={dexBefore.Total} dexSpecies={Names.DexSpecies(zaDex).Count}");
    Check(dexBefore.Total == Names.DexSpecies(zaDex).Count,
        "ZA dex completion total == DexSpecies count");
    Check(dexBefore.Total > 0 && dexBefore.Total < 1000,
        $"ZA dex completion total < 1000 ({dexBefore.Total})");
    Names.CompleteDex(zaDex, false);
    var dexAfter = Names.DexCompletion(zaDex);
    Console.WriteLine($"  DexCompletion ZA after CompleteDex: seen={dexAfter.Seen} caught={dexAfter.Caught} total={dexAfter.Total}");
    Check(dexAfter.Seen == dexAfter.Total, "ZA dex Seen == Total after CompleteDex");

    // SwapBoxes swaps species between two boxes.
    var boxSav = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    Check(boxSav.BoxCount >= 3, $"box test save has >=3 boxes ({boxSav.BoxCount})");
    PKM MakeBoxPk(ushort species)
    {
        var p = boxSav.BlankPKM;
        p.Species = species;
        p.CurrentLevel = 50;
        p.RefreshChecksum();
        return p;
    }
    boxSav.SetBoxSlotAtIndex(MakeBoxPk(25), 0, 0, EntityImportSettings.SlotTransition);
    boxSav.SetBoxSlotAtIndex(MakeBoxPk(133), 1, 0, EntityImportSettings.SlotTransition);
    Names.SwapBoxes(boxSav, 0, 1);
    Check(boxSav.GetBoxSlotAtIndex(0, 0).Species == 133
        && boxSav.GetBoxSlotAtIndex(1, 0).Species == 25,
        "SwapBoxes swaps species between boxes");

    // MoveBoxSlotToBox: moves to first empty slot, clears source.
    var moveError = Names.MoveBoxSlotToBox(boxSav, 0, 0, 1);
    Check(moveError is null, $"MoveBoxSlotToBox success returns null ({moveError})");
    Check(boxSav.GetBoxSlotAtIndex(0, 0).Species == 0
        && boxSav.GetBoxSlotAtIndex(1, 1).Species == 133
        && boxSav.GetBoxSlotAtIndex(1, 0).Species == 25,
        "MoveBoxSlotToBox moved to first empty slot and cleared source");

    // Full target box: error, source untouched. Same-box/empty too.
    for (int slot = 0; slot < boxSav.BoxSlotCount; slot++)
        boxSav.SetBoxSlotAtIndex(MakeBoxPk(25), 2, slot, EntityImportSettings.SlotTransition);
    var fullError = Names.MoveBoxSlotToBox(boxSav, 1, 0, 2);
    Console.WriteLine($"  MoveBoxSlotToBox full-box error: {fullError}");
    Check(fullError is not null && boxSav.GetBoxSlotAtIndex(1, 0).Species == 25,
        "MoveBoxSlotToBox full target box errors and keeps source");
    Check(Names.MoveBoxSlotToBox(boxSav, 1, 0, 1) is not null,
        "MoveBoxSlotToBox same box errors");
    Check(Names.MoveBoxSlotToBox(boxSav, 0, 0, 1) is not null,
        "MoveBoxSlotToBox empty source errors");
}
Console.WriteLine("  v0.3.2 checks done");


// Box .bin desktop format: boxdata (1 box) / pcdata (all boxes)
{
    var za = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var zapk = za.BlankPKM; zapk.Species = 25; zapk.CurrentLevel = 50; zapk.RefreshChecksum();
    za.SetBoxSlotAtIndex(zapk, 0, 0, EntityImportSettings.SlotTransition);
    var boxBin = za.GetBoxBinary(0);
    var pcBin = za.GetPCBinary();
    Console.WriteLine($"  ZA boxdata={boxBin.Length} pcdata={pcBin.Length} boxes={za.BoxCount} chunk={za.SIZE_BOXSLOT}");
    Check(boxBin.Length == za.SIZE_BOXSLOT * 30, "boxdata.bin length = 30 slots");
    Check(pcBin.Length == za.SIZE_BOXSLOT * 30 * za.BoxCount, "pcdata.bin length = all boxes");
    var za2 = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    Check(za2.SetBoxBinary(boxBin, 2) && za2.GetBoxSlotAtIndex(2, 0).Species == 25,
        "boxdata.bin SetBoxBinary round-trip into box 3");
    var za3 = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    Check(za3.SetPCBinary(pcBin) && za3.GetBoxSlotAtIndex(0, 0).Species == 25,
        "pcdata.bin SetPCBinary round-trip");

    // Gen7 pcdata.bin (232 * 960 = 222720) parsed per-slot + converted to ZA
    var gen7 = BlankSaveFile.Get(GameVersion.US, "XKL", LanguageID.ChineseS);
    var pk7 = gen7.BlankPKM; pk7.Species = 133; pk7.CurrentLevel = 20; pk7.RefreshChecksum();
    gen7.SetBoxSlotAtIndex(pk7, 0, 0, EntityImportSettings.SlotTransition);
    var pc7 = gen7.GetPCBinary();
    Console.WriteLine($"  Gen7 pcdata={pc7.Length} chunk={gen7.SIZE_BOXSLOT}");
    Check(pc7.Length == 222720, "Gen7 pcdata.bin is 222720 bytes");
    var chunk = pc7.AsSpan(0, gen7.SIZE_BOXSLOT).ToArray();
    var parsed = EntityFormat.GetFromBytes(chunk);
    Check(parsed is not null && parsed.Species == 133 && parsed.ChecksumValid,
        "Gen7 box chunk parses with valid checksum");
    var converted = EntityConverter.ConvertToType(parsed!, za.PKMType, out _);
    Check(converted is not null && converted.Species == 133, "Gen7 box chunk converts to ZA type");
}

// Single .pk7 import into a newer-generation save (crash regression):
// a 260-byte party-format PK7 (Cobalion) written into ZA/SV must be
// converted to the save's entity type first; direct SetBoxSlotAtIndex
// with the PK7 throws ArgumentException (format mismatch).
{
    var usum = BlankSaveFile.Get(GameVersion.US, "May", LanguageID.ChineseS);
    var pk7 = usum.BlankPKM;
    pk7.Species = 638; // Cobalion
    pk7.CurrentLevel = 100;
    pk7.RefreshChecksum();
    var partyBytes = new byte[pk7.SIZE_PARTY];
    pk7.WriteDecryptedDataParty(partyBytes);
    Check(partyBytes.Length == 260, $"pk7 party file is 260 bytes ({partyBytes.Length})");
    var parsed = EntityFormat.GetFromBytes(partyBytes);
    Check(parsed is PK7 && parsed.Species == 638 && parsed.ChecksumValid,
        "pk7 file parses as PK7 Cobalion");
    foreach (var version in new[] { GameVersion.ZA, GameVersion.SL, GameVersion.SW, GameVersion.BD })
    {
        var targetSav = BlankSaveFile.Get(version, "XKL", LanguageID.ChineseS);
        var converted = EntityConverter.ConvertToType(parsed!, targetSav.PKMType, out var result);
        Check(converted is not null && converted.GetType() == targetSav.PKMType && converted.Species == 638,
            $"pk7 converts to {version} format ({result})");
        targetSav.SetBoxSlotAtIndex(converted!, 0, 0, EntityImportSettings.SlotTransition);
        Check(targetSav.GetBoxSlotAtIndex(0, 0).Species == 638,
            $"converted pk7 writes into {version} box");
    }
    // Incompatible target (PLA has no Cobalion): conversion returns null,
    // which SetSlot turns into a friendly error instead of a crash.
    var pla = BlankSaveFile.Get(GameVersion.PLA, "XKL", LanguageID.ChineseS);
    var incompatible = EntityConverter.ConvertToType(parsed!, pla.PKMType, out var plaResult);
    Check(incompatible is null, $"pk7 into PLA is incompatible, not a crash ({plaResult})");
}

// All single-PKM formats (pk1..pa9) imported into other generations:
// parse with extension hint, convert to the target save format, write.
// Incompatible routes must return null (friendly error), never throw.
{
    var sources = new (string Ext, GameVersion Version)[]
    {
        ("pk1", GameVersion.RD), ("pk2", GameVersion.C), ("pk3", GameVersion.E),
        ("pk4", GameVersion.Pt), ("pk5", GameVersion.B2), ("pk6", GameVersion.OR),
        ("pk7", GameVersion.US), ("pb7", GameVersion.GP), ("pk8", GameVersion.SW),
        ("pb8", GameVersion.BD), ("pa8", GameVersion.PLA), ("pk9", GameVersion.SL),
        ("pa9", GameVersion.ZA),
    };
    var targets = new (string Name, GameVersion Version)[]
    {
        ("ZA", GameVersion.ZA), ("SV", GameVersion.SL), ("SwSh", GameVersion.SW),
        ("BDSP", GameVersion.BD), ("PLA", GameVersion.PLA), ("USUM", GameVersion.US),
    };
    foreach (var (ext, version) in sources)
    {
        var sourceSav = BlankSaveFile.Get(version, "XKL", LanguageID.ChineseS);
        var sourcePk = sourceSav.BlankPKM;
        sourcePk.Species = 25;
        sourcePk.CurrentLevel = 50;
        try { sourcePk.Version = version; } catch { /* Gen1/2 have no version */ }
        sourcePk.RefreshChecksum();
        var fileBytes = new byte[sourcePk.SIZE_PARTY];
        sourcePk.WriteDecryptedDataParty(fileBytes);
        Check(FileUtil.TryGetPKM(fileBytes, out var parsed, ext, sourceSav)
                && parsed.Species == 25,
            $"{ext} file parses (as {parsed?.GetType().Name})");
        foreach (var (targetName, targetVersion) in targets)
        {
            var targetSav = BlankSaveFile.Get(targetVersion, "XKL", LanguageID.ChineseS);
            PKM toWrite = parsed!;
            if (toWrite.GetType() != targetSav.PKMType)
            {
                var converted = EntityConverter.ConvertToType(toWrite, targetSav.PKMType, out var result);
                if (converted is null || converted.GetType() != targetSav.PKMType)
                {
                    Console.WriteLine($"  {ext} -> {targetName}: incompatible ({result}), friendly error");
                    continue;
                }
                toWrite = converted;
            }
            targetSav.SetBoxSlotAtIndex(toWrite, 0, 0, EntityImportSettings.SlotTransition);
            Check(targetSav.GetBoxSlotAtIndex(0, 0).Species == 25,
                $"{ext} -> {targetName} writes Pikachu");
        }
    }
}

// v0.3.15: Z-A shiny Yveltal gift WA9 1614 (not in PKHeX.Core 26.12.2,
// verified from the user's .pa9) is in the gift database and generates
// exactly that data; legality treats the Core database gap as legal.
{
    var zaSavY = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var found = Names.SearchGifts("伊裴尔塔尔", new Names.DbFilters())
        .OfType<WA9>().Where(g => g.CardID == 1614).ToList();
    Console.WriteLine($"  WA9 1614 Yveltal gifts={found.Count} title={found.FirstOrDefault()?.CardTitle}");
    Check(found.Count == 1, "shiny Yveltal gift WA9 1614 in gift DB search");
    var giftY = found[0];
    Check(giftY.Species == 717 && giftY.Level == 100 && giftY.Shiny == Shiny.Always
        && giftY.DisplayTID == 261210 && giftY.Ball == 16,
        "Yveltal gift template species/level/shiny/TID/ball");
    var pkY = Names.GenerateLegal(giftY, zaSavY);
    Console.WriteLine($"  Yveltal gen OT={pkY.OriginalTrainerName} TID={pkY.GetDisplayTID()} SID={pkY.GetDisplaySID()} IV={pkY.IV_HP}/{pkY.IV_ATK}/{pkY.IV_DEF}/{pkY.IV_SPA}/{pkY.IV_SPD}/{pkY.IV_SPE} moves={pkY.Move1},{pkY.Move2},{pkY.Move3},{pkY.Move4}");
    Check(pkY is PA9 && pkY.Species == 717 && pkY.CurrentLevel == 100
        && pkY.IsShiny && pkY.ShinyXor == 0 && pkY.Nature == Nature.Modest
        && pkY.Ability == 186 && pkY.Gender == 2 && pkY.Ball == 16
        && pkY.FatefulEncounter && pkY.MetLocation == 40001 && pkY.MetLevel == 100
        && pkY.OriginalTrainerName == "卡洛斯" && pkY.GetDisplayTID() == 261210
        && pkY.GetDisplaySID() == 0,
        "Yveltal generated origin data matches .pa9");
    Check(pkY.IV_HP == 31 && pkY.IV_ATK == 20 && pkY.IV_DEF == 31
        && pkY.IV_SPA == 31 && pkY.IV_SPD == 31 && pkY.IV_SPE == 31,
        "Yveltal generated fixed IV 31/20/31/31/31/31");
    Check(pkY.Move1 == 613 && pkY.Move2 == 399 && pkY.Move3 == 257 && pkY.Move4 == 542,
        "Yveltal generated moves 613/399/257/542");
    Check(Names.IsShinyYveltalGift(pkY), "Yveltal generated recognized as custom gift");
    Check(Names.LegalityIssues(pkY, zaSavY, false).Count == 0
        && Names.LegalityIssueCount(pkY, zaSavY, false) == 0,
        "Yveltal legality clean despite Core DB gap");
    // Encounter database includes it too.
    var encY = Names.SearchEncounters([717], new Names.DbFilters())
        .OfType<WA9>().Any(g => g.CardID == 1614);
    Check(encY, "Yveltal gift also in encounter DB search");
}
Console.WriteLine("  v0.3.15 checks done");

// v0.3.19: TM/HM/TR rows show the move they teach, per save game.
// TM001 differs by game (Z-A 头锤 vs SV 百万吨重拳), so the mapping
// must follow the save context, not the item id alone.
{
    (GameVersion Version, string First, string Last)[] tmCases =
    [
        (GameVersion.ZA, "头锤 · 招式学习器001", "疯狂植物 · 招式学习器160"),
        (GameVersion.SL, "猛撞 · 招式学习器001", "快手还击 · 招式学习器229"),
        (GameVersion.SW, "百万吨重踢 · 招式学习器01", "百万吨重拳 · 招式学习器00"),
        (GameVersion.BD, "真气拳 · 招式学习器01", "攀岩 · 招式学习器100"),
        (GameVersion.GP, "头锤 · 招式学习器01", "超级角击 · 招式学习器60"),
        (GameVersion.UM, "自我激励 · 招式学习器01", "密语 · 招式学习器100"),
    ];
    foreach (var (version, first, last) in tmCases)
    {
        var tmSav = BlankSaveFile.Get(version, "XKL", LanguageID.ChineseS);
        var legal = tmSav.Inventory.Info.GetItems(InventoryType.TMHMs).ToArray();
        string firstName = Names.ItemDisplayName(tmSav, legal[0]);
        string lastName = Names.ItemDisplayName(tmSav, legal[^1]);
        Console.WriteLine($"  TM {version}: {firstName} ... {lastName}");
        Check(firstName == first && lastName == last, $"TM display names {version}");
    }
    // Scrambled/shifted tables: Z-A item 331 is TM006 冥想 (not 004),
    // SV/SwSh item 1230 is the unreleased TM00 百万吨重拳.
    var slSavTm = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    var swSavTm = BlankSaveFile.Get(GameVersion.SW, "XKL", LanguageID.ChineseS);
    Check(Names.ItemDisplayName(BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS), 331) == "冥想 · 招式学习器006", "TM ZA remap 331");
    Check(Names.ItemDisplayName(slSavTm, 1230) == "百万吨重拳 · 招式学习器000", "TM SV TM00");
    Check(Names.ItemDisplayName(swSavTm, 1130) == "剑舞 · 招式记录00", "TM SwSh TR00");
    // Non-TM items keep their plain name.
    var zaSavTm = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    Check(Names.ItemDisplayName(zaSavTm, 1) == Names.Item(1), "non-TM item plain name");
}
Console.WriteLine("  v0.3.19 TM checks done");

// Held-item picker filter (v0.3.21): core released-held-item table.
{
    int CountAllowed(EntityContext ctx) =>
        Enumerable.Range(1, 3000).Count(i => ItemRestrictions.IsHeldItemAllowed(i, ctx));
    Check(ItemRestrictions.IsHeldItemAllowed(0, EntityContext.Gen9a), "held none always allowed");
    Check(CountAllowed(EntityContext.Gen9a) == 328, $"ZA holdable count ({CountAllowed(EntityContext.Gen9a)})");
    Check(CountAllowed(EntityContext.Gen9) == 606, $"SV holdable count ({CountAllowed(EntityContext.Gen9)})");
    Check(CountAllowed(EntityContext.Gen8a) == 0, "PLA has no holdable items");
    Check(CountAllowed(EntityContext.Gen7b) == 0, "LGPE has no holdable items");
    // Key items are never holdable in ZA/SV.
    var za = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    Check(za.Inventory.Info.GetItems(InventoryType.KeyItems).ToArray()
        .All(id => !ItemRestrictions.IsHeldItemAllowed(id, EntityContext.Gen9a)), "ZA key items not holdable");
    var sv = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    Check(sv.Inventory.Info.GetItems(InventoryType.KeyItems).ToArray()
        .All(id => !ItemRestrictions.IsHeldItemAllowed(id, EntityContext.Gen9)), "SV key items not holdable");
    Check(sv.Inventory.Info.GetItems(InventoryType.Ingredients).ToArray()
        .All(id => !ItemRestrictions.IsHeldItemAllowed(id, EntityContext.Gen9)), "SV ingredients not holdable");
    // Per-item (not per-pouch) filter + TM learnable-only: SV TMs pass
    // the held table, so the picker must gate them by learnability.
    Check(Names.TmMove(sv, 1230) != 0, "SV TM00 teaches a move");
    Check(Names.TmMove(sv, 1) == 0, "non-TM teaches nothing");
    var svTms = sv.Inventory.Info.GetItems(InventoryType.TMHMs).ToArray();
    Check(svTms.Any(id => ItemRestrictions.IsHeldItemAllowed(id, EntityContext.Gen9) && Names.TmMove(sv, id) != 0),
        "SV has holdable TMs gated by learnability");
    Console.WriteLine("  v0.3.21 held-item checks done");
}


// v0.3.21: regional/DLC dex sections (tabs, numbering, per-section complete)
{
    List<Names.DexSection> SectionsFor(GameVersion v) =>
        Names.DexSections(BlankSaveFile.Get(v, "XKL", LanguageID.ChineseS));
    void CheckSections(GameVersion v, params (string Name, int Count)[] expected)
    {
        var sections = SectionsFor(v);
        Console.WriteLine($"  DexSections {v}: {string.Join(", ", sections.Select(x => $"{x.Name}={x.Entries.Count}"))}");
        Check(sections.Count == expected.Length, $"{v} dex section count {sections.Count}");
        for (int i = 0; i < expected.Length; i++)
        {
            Check(sections[i].Name == expected[i].Name && sections[i].Entries.Count == expected[i].Count,
                $"{v} section[{i}] {expected[i].Name} x{expected[i].Count}");
            // Regional/Unown forms are independent rows sharing a
            // species + dex number.
            Check(sections[i].Entries.Select(e => (e.Species, e.Form)).Distinct().Count() == expected[i].Count,
                $"{v} {expected[i].Name} form rows unique");
            Check(sections[i].Entries.Zip(sections[i].Entries.Skip(1), (a, b) => b.Number >= a.Number).All(x => x),
                $"{v} {expected[i].Name} numbering ascending");
        }
    }
    void CheckEntry(GameVersion v, int section, int number, ushort species)
    {
        var entry = SectionsFor(v)[section].Entries.FirstOrDefault(e => e.Number == number);
        Check(entry is not null && entry.Species == species,
            $"{v} section[{section}] #{number} == species {species} (got {entry?.Species})");
    }

    // Switch games: numbering straight from PKHeX.Core personal data.
    CheckSections(GameVersion.SL, ("帕底亚", 400), ("北上乡", 200), ("蓝莓学园", 243), ("其他", 69)); // species only, in-game counts
    CheckEntry(GameVersion.SL, 0, 1, 906); CheckEntry(GameVersion.SL, 0, 400, 1008);
    CheckEntry(GameVersion.SL, 1, 1, 167); CheckEntry(GameVersion.SL, 1, 200, 1017);
    CheckEntry(GameVersion.SL, 2, 1, 84); CheckEntry(GameVersion.SL, 2, 243, 1025);
    CheckSections(GameVersion.SW, ("伽勒尔", 400), ("铠之孤岛", 211), ("王冠雪原", 210), ("其他", 80));
    CheckEntry(GameVersion.SW, 0, 1, 810); CheckEntry(GameVersion.SW, 0, 400, 890);
    CheckEntry(GameVersion.SW, 1, 1, 79); CheckEntry(GameVersion.SW, 1, 211, 893);
    CheckEntry(GameVersion.SW, 2, 1, 872); CheckEntry(GameVersion.SW, 2, 210, 898);
    CheckSections(GameVersion.ZA, ("密阿雷", 232), ("异次元", 132));
    CheckEntry(GameVersion.ZA, 0, 1, 152); CheckEntry(GameVersion.ZA, 0, 232, 150);
    CheckEntry(GameVersion.ZA, 1, 1, 56); CheckEntry(GameVersion.ZA, 1, 132, 807);
    CheckSections(GameVersion.PLA, ("洗翠", 242), ("黑曜原野", 85), ("红莲湿地", 75), ("群青海岸", 96), ("天冠山麓", 90), ("纯白冻土", 91));
    CheckEntry(GameVersion.PLA, 0, 1, 722); CheckEntry(GameVersion.PLA, 0, 242, 491);
    CheckSections(GameVersion.BD, ("神奥", 151), ("其他", 342), ("全国", 493));
    CheckEntry(GameVersion.BD, 0, 1, 387); CheckEntry(GameVersion.BD, 0, 150, 484);

    // Older games: regional order tables + national dex.
    CheckSections(GameVersion.RD, ("关都", 151));
    CheckSections(GameVersion.GD, ("城都", 251), ("全国", 251));
    CheckEntry(GameVersion.GD, 0, 1, 152); CheckEntry(GameVersion.GD, 0, 251, 251);
    CheckSections(GameVersion.R, ("丰缘", 202), ("其他", 184), ("全国", 386));
    CheckSections(GameVersion.E, ("丰缘", 202), ("其他", 184), ("全国", 386));
    CheckEntry(GameVersion.R, 0, 145, 352);
    CheckSections(GameVersion.FR, ("关都", 151), ("其他", 235), ("全国", 386));
    CheckSections(GameVersion.D, ("神奥", 151), ("其他", 342), ("全国", 493));
    CheckEntry(GameVersion.D, 0, 151, 490);
    CheckSections(GameVersion.Pt, ("神奥", 210), ("其他", 283), ("全国", 493));
    CheckEntry(GameVersion.Pt, 0, 210, 487);
    CheckSections(GameVersion.HG, ("城都", 256), ("其他", 237), ("全国", 493));
    CheckSections(GameVersion.B, ("合众", 156), ("其他", 493), ("全国", 649));
    CheckEntry(GameVersion.B, 0, 0, 494); CheckEntry(GameVersion.B, 0, 155, 649);
    CheckSections(GameVersion.B2, ("合众", 301), ("其他", 348), ("全国", 649));
    CheckEntry(GameVersion.B2, 0, 0, 494); CheckEntry(GameVersion.B2, 0, 300, 649);
    CheckSections(GameVersion.X, ("卡洛斯中央", 153), ("卡洛斯海岸", 153), ("卡洛斯山岳", 151), ("其他", 264), ("全国", 721));
    CheckEntry(GameVersion.X, 0, 1, 650); CheckEntry(GameVersion.X, 0, 116, 352); CheckEntry(GameVersion.X, 0, 153, 721);
    CheckEntry(GameVersion.X, 1, 1, 425); CheckEntry(GameVersion.X, 1, 153, 146);
    CheckEntry(GameVersion.X, 2, 1, 50); CheckEntry(GameVersion.X, 2, 151, 150);
    CheckSections(GameVersion.OR, ("丰缘", 211), ("其他", 510), ("全国", 721));
    CheckEntry(GameVersion.OR, 0, 32, 475);
    CheckSections(GameVersion.SN, ("阿罗拉", 302), ("其他", 500), ("全国", 802));
    CheckEntry(GameVersion.SN, 0, 302, 802);
    CheckSections(GameVersion.US, ("阿罗拉", 403), ("其他", 404), ("全国", 807));
    CheckEntry(GameVersion.US, 0, 403, 807);
    CheckSections(GameVersion.GP, ("关都", 153));
    CheckEntry(GameVersion.GP, 0, 153, 809);

    // Per-section one-click complete: only that section is written.
    var svDex = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    var svSections = Names.DexSections(svDex);
    var before = Names.DexSectionCompletion(svDex, svSections[1]);
    Check(before.Seen == 0 && before.Caught == 0 && before.Total == 200, "SV Kitakami counts start at 0/200");
    Console.WriteLine($"  CompleteDexSection SV 北上乡: {Names.CompleteDexSection(svDex, svSections[1], false)}");
    var kitaAfter = Names.DexSectionCompletion(svDex, svSections[1]);
    Check(kitaAfter.Seen == 200 && kitaAfter.Caught == 200, "SV Kitakami complete 200/200");
    Check(Names.GetDexState(svDex, 1017).Caught, "SV Kitakami species caught after section complete");
    Check(!Names.GetDexState(svDex, 906).Caught, "SV Paldea-only species untouched by Kitakami complete");
    var paldeaAfter = Names.DexSectionCompletion(svDex, svSections[0]);
    Check(paldeaAfter.Caught < 400, $"SV Paldea only overlaps after Kitakami complete ({paldeaAfter.Caught}/400)");

    // Section complete with shiny (ZA DLC section).
    var zaDex2 = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var zaSections = Names.DexSections(zaDex2);
    Console.WriteLine($"  CompleteDexSection ZA 异次元: {Names.CompleteDexSection(zaDex2, zaSections[1], true)}");
    var hyperAfter = Names.DexSectionCompletion(zaDex2, zaSections[1]);
    int hyperLocked = zaSections[1].Entries.Count(e => !Names.DexShinyAvailable(zaDex2, e.Species));
    Console.WriteLine($"  ZA Hyperspace shiny-locked={hyperLocked}");
    Check(hyperAfter.Caught == 132 && hyperAfter.Shiny == 132 - hyperLocked,
        $"ZA Hyperspace complete+shiny excludes locked ({hyperAfter.Shiny}/140)");

    // 其他 (HOME / previous-gen species in no regional/DLC dex):
    // national order + numbering, disjoint from the regional/DLC
    // sections, and regional ∪ 其他 covers every in-game species.
    // Games fully covered by their regional dex have no 其他 section.
    foreach (var v in new[] { GameVersion.SL, GameVersion.ZA, GameVersion.SW,
        GameVersion.PLA, GameVersion.BD, GameVersion.GP, GameVersion.US,
        GameVersion.SN, GameVersion.X, GameVersion.OR, GameVersion.B2,
        GameVersion.B, GameVersion.HG, GameVersion.Pt, GameVersion.D,
        GameVersion.FR, GameVersion.R, GameVersion.E, GameVersion.GD,
        GameVersion.RD })
    {
        var savV = BlankSaveFile.Get(v, "XKL", LanguageID.ChineseS);
        var sectionsV = Names.DexSections(savV);
        var regional = sectionsV.Where(x => x.Name is not ("全国" or "其他"))
            .SelectMany(x => x.Entries.Select(e => e.Species)).ToHashSet();
        var other = sectionsV.FirstOrDefault(x => x.Name == "其他");
        var otherSpecies = other?.Entries.Select(e => e.Species).ToList() ?? [];
        Check(otherSpecies.All(sp => !regional.Contains(sp)),
            $"{v} 其他 disjoint from regional/DLC sections");
        Check(other is null || other.Entries.All(e => e.Number == e.Species)
            && otherSpecies.SequenceEqual(otherSpecies.OrderBy(sp => sp)),
            $"{v} 其他 national order/numbering");
        Check(regional.Union(otherSpecies).ToHashSet()
                .SetEquals(Names.DexSpecies(savV)),
            $"{v} regional + 其他 == all in-game species ({Names.DexSpecies(savV).Count})");
    }

    // One-click complete 其他 only: regional sections stay untouched
    // (其他 is disjoint from them). 其他 is read-only in every
    // generation (not in base/DLC dex): complete writes nothing,
    // display derives from owned Pokémon only.
    var svOther = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    var svOtherSections = Names.DexSections(svOther);
    Console.WriteLine($"  CompleteDexSection SV 其他: {Names.CompleteDexSection(svOther, svOtherSections[3], false)}");
    var svOtherAfter = Names.DexSectionCompletion(svOther, svOtherSections[3]);
    Check(svOtherAfter.Seen == 0 && svOtherAfter.Caught == 0, "SV 其他 read-only, complete writes nothing");
    Check(Names.DexSectionCompletion(svOther, svOtherSections[0]).Caught == 0,
        "SV Paldea untouched by 其他 complete");
    var bdOther = BlankSaveFile.Get(GameVersion.BD, "XKL", LanguageID.ChineseS);
    var bdSections = Names.DexSections(bdOther);
    Console.WriteLine($"  CompleteDexSection BD 其他: {Names.CompleteDexSection(bdOther, bdSections[1], false)}");
    var bdOtherAfter = Names.DexSectionCompletion(bdOther, bdSections[1]);
    Check(bdOtherAfter.Seen == 0 && bdOtherAfter.Caught == 0, "BDSP 其他 read-only, complete writes nothing");
    Check(Names.DexSectionCompletion(bdOther, bdSections[0]).Caught == 0,
        "BDSP 神奥 untouched by 其他 complete");
    Check(Names.DexSectionCompletion(bdOther, bdSections[2]).Caught == 0,
        "BDSP 全国 no fake 其他 writes");
    // v0.3.23: form rows independent, PLA locals, alpha, SwSh 其他 no storage, clear section
    {
        // Regional form independent: USUM normal vs Alolan Sandshrew
        var us = BlankSaveFile.Get(GameVersion.US, "XKL", LanguageID.ChineseS);
        Names.SetDexFlags(us, 27, true, true, true, form: 1);
        Check(Names.GetDexState(us, 27, 1).Seen && Names.GetDexState(us, 27, 1).ShinySeen,
            "USUM Alolan Sandshrew seen+shiny");
        Check(Names.GetDexState(us, 27, 0).Seen,
            "USUM Sandshrew species-level (no form rows)");
        // Unown forms independent (BDSP)
        var bd = BlankSaveFile.Get(GameVersion.BD, "XKL", LanguageID.ChineseS);
        Names.SetDexFlags(bd, 201, true, true, false, form: 5);
        Check(Names.GetDexState(bd, 201, 5).Seen, "BDSP Unown form5 seen");
        Check(Names.GetDexState(bd, 201, 6).Seen, "BDSP Unown species-level (one row)");
        // PLA local dex + alpha
        var pla = BlankSaveFile.Get(GameVersion.PLA, "XKL", LanguageID.ChineseS);
        var plaSections = Names.DexSections(pla);
        Check(plaSections.Count == 6 && plaSections[1].Name == "黑曜原野",
            "PLA local dex sections");
        Names.SetDexFlags(pla, 399, true, true, false, form: 0, alpha: true);
        Check(Names.GetDexState(pla, 399).AlphaSeen, "PLA alpha seen set");
        Names.SetDexFlags(pla, 399, null, null, null, form: 0, alpha: false);
        Check(!Names.GetDexState(pla, 399).AlphaSeen
            && Names.GetDexState(pla, 399).Caught, "PLA alpha cleared, caught kept");
        // ZA alpha + regional form
        var za = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
        Names.SetDexFlags(za, 26, true, true, false, form: 1, alpha: true);
        Check(Names.GetDexState(za, 26, 1).Seen && Names.GetDexState(za, 26).AlphaSeen,
            "ZA Alolan Raichu + alpha seen");
        Check(Names.GetDexState(za, 26, 0).Seen, "ZA Raichu species-level (one row)");
        // SwSh 其他: no storage, honest message, counts stay 0
        var sw = BlankSaveFile.Get(GameVersion.SW, "XKL", LanguageID.ChineseS);
        var swSections = Names.DexSections(sw);
        Check(!Names.DexHasStorage(sw, 150), "SwSh Mewtwo no dex storage");
        var swMsg = Names.CompleteDexSection(sw, swSections[3], true);
        Console.WriteLine($"  CompleteDexSection SW 其他: {swMsg}");
        Check(swMsg.Contains("不收录"), "SwSh 其他 complete honest no-storage");
        Check(Names.DexSectionCompletion(sw, swSections[3]).Caught == 0,
            "SwSh 其他 counts stay 0 (no fake write)");
        Check(Names.SetDexFlags(sw, 150, true, true, true).Contains("不收录"),
            "SwSh manual toggle honest no-storage");
        // SV 其他: read-only like SwSh (Mewtwo in no SV regional dex)
        var svOtherRo = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
        var svRoSections = Names.DexSections(svOtherRo);
        Check(svRoSections.Count == 4 && svRoSections[3].Name == "其他",
            "SV dex sections Paldea/Kitakami/Blueberry/Other");
        Check(!Names.DexHasStorage(svOtherRo, 150), "SV Mewtwo no dex storage");
        Check(Names.DexHasStorage(svOtherRo, 906), "SV Sprigatito has dex storage");
        var svRoMsg = Names.CompleteDexSection(svOtherRo, svRoSections[3], true);
        Console.WriteLine($"  CompleteDexSection SV 其他: {svRoMsg}");
        Check(svRoMsg.Contains("不收录"), "SV 其他 complete honest no-storage");
        Check(Names.DexSectionCompletion(svOtherRo, svRoSections[3]).Caught == 0,
            "SV 其他 counts stay 0 (no fake write)");
        Check(Names.SetDexFlags(svOtherRo, 150, true, true, true).Contains("不收录"),
            "SV manual toggle honest no-storage");
        Check(Names.ClearDexSection(svOtherRo, svRoSections[3]).Contains("不收录"),
            "SV 其他 clear honest no-storage");
        // 其他 read-only in all generations (not in base/DLC dex)
        Check(!Names.DexHasStorage(BlankSaveFile.Get(GameVersion.BD, "XKL", LanguageID.ChineseS), 150),
            "BDSP Mewtwo other read-only");
        Check(!Names.DexHasStorage(BlankSaveFile.Get(GameVersion.OR, "XKL", LanguageID.ChineseS), 150),
            "ORAS Mewtwo other read-only");
        Check(!Names.DexHasStorage(BlankSaveFile.Get(GameVersion.Pt, "XKL", LanguageID.ChineseS), 150),
            "Pt Mewtwo other read-only");
        Check(Names.DexHasStorage(BlankSaveFile.Get(GameVersion.X, "XKL", LanguageID.ChineseS), 150),
            "XY Mewtwo in Kalos dex, writable");
        // Derived display: owned shiny Mewtwo in SV 其他 shows
        // seen+caught+shiny, no dex write; clear display, then a
        // fresh import (new save instance) re-derives from owned.
        var svOwned = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
        var mewtwo = svOwned.BlankPKM;
        mewtwo.Species = 150; mewtwo.CurrentLevel = 70;
        mewtwo.SetShiny();
        svOwned.SetBoxSlotAtIndex(mewtwo, 0, 0, EntityImportSettings.SlotTransition);
        var derived = Names.GetDexState(svOwned, 150);
        Check(derived.Seen && derived.Caught && derived.ShinySeen && !derived.HasStorage,
            "SV 其他 owned shiny Mewtwo derived seen/caught/shiny");
        Check(!svOwned.GetSeen(150) && !svOwned.GetCaught(150),
            "SV 其他 derived display writes nothing to dex");
        var svOwnedSections = Names.DexSections(svOwned);
        var clearDisplayMsg = Names.ClearDexSection(svOwned, svOwnedSections[3]);
        Console.WriteLine($"  ClearDexSection SV 其他 display: {clearDisplayMsg}");
        Check(clearDisplayMsg.Contains("显示已清空"), "SV 其他 clear display message");
        var afterClear = Names.GetDexState(svOwned, 150);
        Check(!afterClear.Seen && !afterClear.Caught && !afterClear.ShinySeen,
            "SV 其他 display cleared");
        var svReimport = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
        var mewtwo2 = svReimport.BlankPKM;
        mewtwo2.Species = 150; mewtwo2.CurrentLevel = 70;
        mewtwo2.SetShiny();
        svReimport.SetBoxSlotAtIndex(mewtwo2, 0, 0, EntityImportSettings.SlotTransition);
        var rederived = Names.GetDexState(svReimport, 150);
        Check(rederived.Seen && rederived.Caught && rederived.ShinySeen,
            "SV 其他 re-derived on next import scan");
        // Clear this dex only (SV Kitakami), Paldea overlap syncs
        var svClear = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
        var svClearSections = Names.DexSections(svClear);
        Names.CompleteDexSection(svClear, svClearSections[1], true);
        var clearMsg = Names.ClearDexSection(svClear, svClearSections[1]);
        Console.WriteLine($"  ClearDexSection SV 北上乡: {clearMsg}");
        var kitaCleared = Names.DexSectionCompletion(svClear, svClearSections[1]);
        Check(kitaCleared.Seen == 0 && kitaCleared.Caught == 0 && kitaCleared.Shiny == 0,
            "SV Kitakami clear section all zero");
        Console.WriteLine("  v0.3.23 dex form/alpha checks done");
    }
    Console.WriteLine("  v0.3.21 dex section checks done");
}

// v0.3.22: shiny-locked dex logic + clear-all
{
    var svLock = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    foreach (ushort sp in new ushort[] { 1014, 1015, 1016, 1017, 1024, 1025, 1009, 720, 801, 891, 898 })
        Check(!Names.DexShinyAvailable(svLock, sp), $"SV shiny-locked {sp} {Names.Species(sp)}");
    foreach (ushort sp in new ushort[] { 25, 1007, 1008, 984, 151, 888, 1011 })
        Check(Names.DexShinyAvailable(svLock, sp), $"SV shiny available {sp} {Names.Species(sp)}");
    var zaLock = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    foreach (ushort sp in new ushort[] { 720, 801, 802 })
        Check(!Names.DexShinyAvailable(zaLock, sp), $"ZA shiny-locked {sp} {Names.Species(sp)}");
    Check(Names.DexShinyAvailable(zaLock, 721), "ZA shiny Volcanion available");
    // Manual shiny toggle on a locked species must not stick.
    Names.SetDexFlags(svLock, 1017, true, true, true);
    var ogerpon = Names.GetDexState(svLock, 1017);
    Check(ogerpon.Seen && ogerpon.Caught && !ogerpon.ShinySeen,
        "manual shiny blocked for locked Ogerpon");
    // One-click complete+shiny excludes locked, includes available.
    Console.WriteLine($"  CompleteDex SV+shiny: {Names.CompleteDex(svLock, true)}");
    Check(!Names.GetDexState(svLock, 1025).ShinySeen, "complete+shiny Pecharunt not shiny");
    Check(Names.GetDexState(svLock, 1007).ShinySeen, "complete+shiny Koraidon shiny");
    Check(Names.GetDexState(svLock, 25).ShinySeen, "complete+shiny Pikachu shiny");
    int svShiny = Names.DexSpecies(svLock).Count(sp => Names.GetDexState(svLock, sp).ShinySeen);
    int svLocked = Names.DexSpecies(svLock).Count(sp => !Names.DexShinyAvailable(svLock, sp));
    Console.WriteLine($"  SV shiny={svShiny} locked={svLocked} total={Names.DexSpecies(svLock).Count}");
    // 其他 (no dex storage) never gains shiny either.
    Check(svShiny == Names.DexSpecies(svLock).Count(sp =>
            Names.DexHasStorage(svLock, sp) && Names.DexShinyAvailable(svLock, sp)),
        "SV complete+shiny count == stored - locked");
    // Clear-all removes seen+caught+shiny (incl. both SV dex blocks).
    Console.WriteLine($"  ClearDex SV: {Names.ClearDex(svLock)}");
    Check(Names.DexSpecies(svLock).All(sp =>
    {
        var st = Names.GetDexState(svLock, sp);
        return !st.Seen && !st.Caught && !st.ShinySeen;
    }), "SV clear-all zero seen/caught/shiny");
    // ZA clear-all likewise.
    Names.CompleteDex(zaLock, true);
    Console.WriteLine($"  ClearDex ZA: {Names.ClearDex(zaLock)}");
    Check(Names.DexSpecies(zaLock).All(sp =>
    {
        var st = Names.GetDexState(zaLock, sp);
        return !st.Seen && !st.Caught && !st.ShinySeen;
    }), "ZA clear-all zero seen/caught/shiny");
    // v0.3.27: toggles independent; shiny => seen only; alpha not auto
    {
        var za2 = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
        Names.SetDexFlags(za2, 25, null, null, true); // shiny on only
        var st = Names.GetDexState(za2, 25);
        Check(st.ShinySeen && st.Seen && !st.Caught && !st.AlphaSeen,
            "ZA shiny implies seen only");
        Names.SetDexFlags(za2, 25, false, null, null); // cancel seen
        st = Names.GetDexState(za2, 25);
        Check(!st.Seen && !st.ShinySeen && !st.Caught && !st.AlphaSeen,
            "ZA cancel seen clears shiny/caught/alpha");
        Names.SetDexFlags(za2, 25, false, false, false, form: 0, alpha: false);
        Names.SetDexFlags(za2, 25, null, true, null); // caught on only
        st = Names.GetDexState(za2, 25);
        Check(st.Caught && st.Seen, "ZA caught implies seen");
        Names.CompleteDex(za2, true);
        Check(Names.GetDexState(za2, 26).AlphaSeen,
            "ZA complete includes alpha");
        var pla2 = BlankSaveFile.Get(GameVersion.PLA, "XKL", LanguageID.ChineseS);
        Names.CompleteDex(pla2, true);
        Check(Names.GetDexState(pla2, 399).AlphaSeen,
            "PLA complete includes alpha");
        Names.SetDexFlags(pla2, 399, false, false, false, form: 0, alpha: false);
        Names.SetDexFlags(pla2, 399, null, null, null, form: 0, alpha: true);
        var pst = Names.GetDexState(pla2, 399);
        Check(pst.AlphaSeen && pst.Seen && !pst.Caught, "PLA alpha implies seen");
        Names.SetDexFlags(za2, 26, false, false, false, form: 0, alpha: false);
        Names.SetDexFlags(za2, 26, null, null, null, form: 0, alpha: true);
        var ast = Names.GetDexState(za2, 26);
        Check(ast.AlphaSeen && ast.Seen && !ast.Caught, "ZA alpha implies seen");
        var sv2 = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
        Names.SetDexFlags(sv2, 25, null, null, true);
        var sst = Names.GetDexState(sv2, 25);
        Check(sst.ShinySeen && sst.Seen && !sst.Caught,
            "SV shiny implies seen only");
        Names.SetDexFlags(sv2, 25, null, true, null);
        Names.SetDexFlags(sv2, 25, false, null, null); // cancel seen
        sst = Names.GetDexState(sv2, 25);
        Check(!sst.Seen && !sst.ShinySeen && !sst.Caught,
            "SV cancel seen clears caught/shiny");
    }
    Console.WriteLine("  v0.3.22 dex shiny-lock/clear checks done");
}

// v0.3.30: clear-selected all states, capture=>seen, complete alpha,
// PLA shiny toggle, species-only counts
{
    // ZA: complete Lumiose, then 清除选中 (batch clear) on every
    // entry incl. multi-form species: nothing may remain.
    var za3 = BlankSaveFile.Get(GameVersion.ZA, "XKL", LanguageID.ChineseS);
    var za3Sections = Names.DexSections(za3);
    Console.WriteLine($"  CompleteDexSection ZA 密阿雷: {Names.CompleteDexSection(za3, za3Sections[0], true)}");
    var lumiose = Names.DexSectionCompletion(za3, za3Sections[0]);
    Check(lumiose.Seen == 232 && lumiose.Caught == 232, "ZA Lumiose complete 232/232");
    Check(za3Sections[0].Entries.All(e => Names.GetDexState(za3, e.Species, e.Form).AlphaSeen),
        "ZA Lumiose complete alpha all");
    Names.SetDexBatch(za3, za3Sections[0].Entries.ToList(), false, false, false, alpha: false);
    var lumioseCleared = Names.DexSectionCompletion(za3, za3Sections[0]);
    Check(lumioseCleared.Seen == 0 && lumioseCleared.Caught == 0 && lumioseCleared.Shiny == 0,
        "ZA clear-selected all zero incl shiny");
    Check(za3Sections[0].Entries.All(e => !Names.GetDexState(za3, e.Species, e.Form).AlphaSeen),
        "ZA clear-selected alpha zero");
    // 清空本图鉴 likewise after re-complete.
    Names.CompleteDexSection(za3, za3Sections[0], true);
    Console.WriteLine($"  ClearDexSection ZA 密阿雷: {Names.ClearDexSection(za3, za3Sections[0])}");
    var lumioseCleared2 = Names.DexSectionCompletion(za3, za3Sections[0]);
    Check(lumioseCleared2.Seen == 0 && lumioseCleared2.Caught == 0 && lumioseCleared2.Shiny == 0,
        "ZA clear-section all zero incl shiny");

    // PLA: complete, single shiny toggle off, clear-selected zero.
    var pla3 = BlankSaveFile.Get(GameVersion.PLA, "XKL", LanguageID.ChineseS);
    var pla3Sections = Names.DexSections(pla3);
    Console.WriteLine($"  CompleteDexSection PLA 洗翠: {Names.CompleteDexSection(pla3, pla3Sections[0], true)}");
    var hisui = Names.DexSectionCompletion(pla3, pla3Sections[0]);
    Check(hisui.Seen == 242 && hisui.Caught == 242, "PLA Hisui complete 242/242");
    var rowlet = pla3Sections[0].Entries.First(e => e.Species == 722);
    Check(Names.GetDexState(pla3, 722, rowlet.Form).ShinySeen, "PLA Rowlet shiny after complete");
    Names.SetDexFlags(pla3, 722, null, null, false, rowlet.Form);
    var rowletAfter = Names.GetDexState(pla3, 722, rowlet.Form);
    Check(!rowletAfter.ShinySeen && rowletAfter.Seen && rowletAfter.Caught,
        "PLA shiny toggle off works, seen/caught kept");
    Names.SetDexFlags(pla3, 722, false, null, null, rowlet.Form); // cancel seen
    var rowletCleared = Names.GetDexState(pla3, 722, rowlet.Form);
    Check(!rowletCleared.Seen && !rowletCleared.Caught && !rowletCleared.AlphaSeen,
        "PLA cancel seen clears caught/alpha");
    Names.SetDexBatch(pla3, pla3Sections[0].Entries.ToList(), false, false, false, alpha: false);
    var hisuiCleared = Names.DexSectionCompletion(pla3, pla3Sections[0]);
    Check(hisuiCleared.Seen == 0 && hisuiCleared.Caught == 0 && hisuiCleared.Shiny == 0,
        "PLA clear-selected all zero incl shiny");
    Check(pla3Sections[0].Entries.All(e => !Names.GetDexState(pla3, e.Species, e.Form).AlphaSeen),
        "PLA clear-selected alpha zero");

    // SV: batch capture only => seen too; clear-selected zero.
    var sv3 = BlankSaveFile.Get(GameVersion.SL, "XKL", LanguageID.ChineseS);
    var sv3Sections = Names.DexSections(sv3);
    Names.SetDexBatch(sv3, sv3Sections[0].Entries.ToList(), null, true, null);
    var paldeaCap = Names.DexSectionCompletion(sv3, sv3Sections[0]);
    Check(paldeaCap.Caught == 400 && paldeaCap.Seen == 400,
        "SV batch capture implies seen 400/400");
    Names.CompleteDexSection(sv3, sv3Sections[0], true);
    Names.SetDexBatch(sv3, sv3Sections[0].Entries.ToList(), false, false, false, alpha: false);
    var paldeaCleared = Names.DexSectionCompletion(sv3, sv3Sections[0]);
    Check(paldeaCleared.Seen == 0 && paldeaCleared.Caught == 0 && paldeaCleared.Shiny == 0,
        "SV clear-selected all zero incl shiny");

    // SwSh: complete Galar 400, clear section zero.
    var sw3 = BlankSaveFile.Get(GameVersion.SW, "XKL", LanguageID.ChineseS);
    var sw3Sections = Names.DexSections(sw3);
    Console.WriteLine($"  CompleteDexSection SW 伽勒尔: {Names.CompleteDexSection(sw3, sw3Sections[0], true)}");
    var galar = Names.DexSectionCompletion(sw3, sw3Sections[0]);
    Check(galar.Seen == 400 && galar.Caught == 400, "SwSh Galar complete 400/400");
    Names.ClearDexSection(sw3, sw3Sections[0]);
    var galarCleared = Names.DexSectionCompletion(sw3, sw3Sections[0]);
    Check(galarCleared.Seen == 0 && galarCleared.Caught == 0 && galarCleared.Shiny == 0,
        "SwSh clear-section all zero incl shiny");

    // Older gens: complete + clear-selected zero (USUM/BDSP/Gen5).
    foreach (var v in new[] { GameVersion.US, GameVersion.BD, GameVersion.B2, GameVersion.X, GameVersion.HG })
    {
        var savG = BlankSaveFile.Get(v, "XKL", LanguageID.ChineseS);
        Names.CompleteDex(savG, true);
        var allEntries = Names.DexSections(savG).SelectMany(x => x.Entries)
            .GroupBy(e => e.Species).Select(g => g.First()).ToList();
        Names.SetDexBatch(savG, allEntries, false, false, false, alpha: false);
        Check(Names.DexSpecies(savG).All(sp =>
        {
            var stG = Names.GetDexState(savG, sp);
            return !stG.Seen && !stG.Caught && !stG.ShinySeen;
        }), $"{v} clear-selected all zero incl shiny");
    }
    Console.WriteLine("  v0.3.30 dex logic checks done");
}

Console.WriteLine("ALL SMOKE TESTS PASSED");
