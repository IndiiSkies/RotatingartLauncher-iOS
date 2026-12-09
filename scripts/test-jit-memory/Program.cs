using RotatingArtLauncher;
static void Reject(Action action)
{
    try { action(); } catch (InvalidOperationException error) when (error.Message.Contains("Restart")) { return; }
    throw new Exception("Expected a restart requirement.");
}
var fresh = new GameSessionPolicy();
fresh.Validate(true); fresh.Validate(false); // Validation alone must not consume a session.
fresh.RecordStart(true);
Reject(() => fresh.Validate(true));
Reject(() => fresh.Validate(false));
Reject(() => fresh.RecordStart(true));
var interpreted = new GameSessionPolicy();
interpreted.RecordStart(false);
interpreted.Validate(false); interpreted.RecordStart(false); // Preserve baseline JITless behavior.
Reject(() => interpreted.Validate(true));
var restarted = new GameSessionPolicy();
restarted.Validate(true);
Console.WriteLine("PASS: JIT replay and cross-runtime retention require restart; JITless replay and failed readiness checks remain usable.");
