namespace RotatingArtLauncher;

internal sealed class GameSessionPolicy
{
    private bool interpreterStarted;
    private bool jitStarted;

    internal void Validate(bool jit)
    {
        if (jitStarted)
            throw new InvalidOperationException("Restart the launcher before playing again. The previous JIT session keeps its runtime and game assemblies in memory until the app closes.");
        if (jit && interpreterStarted)
            throw new InvalidOperationException("Restart the launcher before switching from JITless to JIT, so both game runtimes do not keep a copy of the game in memory.");
    }

    internal void RecordStart(bool jit)
    {
        Validate(jit);
        if (jit) jitStarted = true;
        else interpreterStarted = true;
    }
}
