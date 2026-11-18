using System.Collections.Concurrent;

namespace LegacyTextureStreaming;

// Generated game wrappers and HookGen accessors share these slots. Published
// delegate chains are immutable, including for calls already in progress.
public sealed class ManagedHookSlot
{
    private static readonly ConcurrentDictionary<string, ManagedHookSlot> Slots = new();
    private readonly List<Delegate> hooks = [];
    private Delegate? original;
    private Func<Delegate, Delegate, Delegate>? link;
    private Delegate? current;

    public static ManagedHookSlot For(string key) => Slots.GetOrAdd(key, static _ => new ManagedHookSlot());
    public Delegate? Current => Volatile.Read(ref current);

    public void Bind(Delegate target, Func<Delegate, Delegate, Delegate> createLink)
    {
        lock (hooks)
        {
            original = target;
            link = createLink;
            Publish();
        }
    }

    public static void Add(string key, Delegate hook) => For(key).Change(hook, add: true);

    public static void Remove(string key, Delegate hook)
    {
        if (Slots.TryGetValue(key, out var slot))
            slot.Change(hook, add: false);
    }

    public static void ClearAll()
    {
        foreach (var slot in Slots.Values)
        {
            lock (slot.hooks)
            {
                slot.hooks.Clear();
                slot.Publish();
            }
        }
    }

    private void Change(Delegate hook, bool add)
    {
        ArgumentNullException.ThrowIfNull(hook);
        lock (hooks)
        {
            if (add)
                hooks.Add(hook);
            else
            {
                var index = hooks.LastIndexOf(hook);
                if (index >= 0)
                    hooks.RemoveAt(index);
            }
            Publish();
        }
    }

    private void Publish()
    {
        Delegate? chain = null;
        if (original is not null && hooks.Count > 0)
        {
            chain = original;
            foreach (var hook in hooks)
                chain = link!(chain, hook);
        }
        Volatile.Write(ref current, chain);
    }
}
