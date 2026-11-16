using System;
using Terraria.ModLoader;

namespace RalSmoke
{
    public sealed class RalSmoke : Mod
    {
        public override void Load() => Console.WriteLine("RAL smoke mod Load() executed");
        public override void PostSetupContent() => Console.WriteLine("RAL smoke mod PostSetupContent() executed");
    }
}
