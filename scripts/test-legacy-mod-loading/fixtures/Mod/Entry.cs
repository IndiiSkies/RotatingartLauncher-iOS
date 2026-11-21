namespace LegacyRegressionMod;
public sealed class Entry : Terraria.ModLoader.Mod
{
    public Newtonsoft.Json.JsonSerializerSettings Json { get; } = new();
    public Microsoft.Xna.Framework.Vector2 Vector { get; }
    public LegacyRegressionDependency.Marker Dependency { get; } = new();
    public object HostValue { get; } = new();
}
