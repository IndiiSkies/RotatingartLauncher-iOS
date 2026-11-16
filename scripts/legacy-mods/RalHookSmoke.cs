using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Terraria.ModLoader;

namespace RalHookSmoke
{
    public sealed class RalHookSmoke : Mod
    {
        private IDisposable hook;

        public static void Target() { }
        private static void Replacement() { }

        public override void Load()
        {
            // The legacy loader exposes MonoMod's Hook directly.
            var hookType = Assembly.Load("MonoMod.RuntimeDetour").GetType("MonoMod.RuntimeDetour.Hook", true);
            var target = typeof(RalHookSmoke).GetMethod(nameof(Target));
            try
            {
                hook = (IDisposable)Activator.CreateInstance(hookType, target, (Action)Replacement);
            }
            catch (TargetInvocationException error) when (error.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            }
        }

        public override void Unload()
        {
            hook?.Dispose();
            hook = null;
        }
    }
}
