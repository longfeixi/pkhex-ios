namespace PKHeXiOS;
/// <summary>Original PKHeX form sprites (b_{id}-{form}.png / shiny b_{id}-{form}s.png), base64 split.</summary>
public static partial class FormSprites
{
	public static readonly Dictionary<string,string> Base64 = new();
	static FormSprites() { Add1(); Add2(); Add3(); Add4(); Add5(); Add6(); Add7(); Add8(); Add9(); Add10(); Add11(); Add12(); }
}
