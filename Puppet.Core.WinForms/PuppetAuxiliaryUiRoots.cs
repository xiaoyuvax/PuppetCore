using System.Runtime.CompilerServices;

namespace Puppet.Core.WinForms
{
    /// <summary>Opt-in registry for WinForms UI roots that are not descendants of their owner form.</summary>
    public static class PuppetAuxiliaryUiRoots
    {
        private sealed class RootSet
        {
            internal readonly object Gate = new();
            internal readonly Dictionary<string, Control> Roots = new(StringComparer.OrdinalIgnoreCase);
        }

        private static readonly ConditionalWeakTable<Control, RootSet> Sets = new();

        /// <summary>Register a disconnected UI surface, such as a NotifyIcon.ContextMenuStrip, under an owner form.</summary>
        public static IDisposable RegisterAuxiliaryUiRoot(this Control owner, string name, Control root)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(root);
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Root name is required.", nameof(name));
            name = name.Trim();
            var set = Sets.GetValue(owner, _ => new RootSet());
            lock (set.Gate)
            {
                if (set.Roots.ContainsKey(name))
                    throw new InvalidOperationException($"Auxiliary UI root '{name}' is already registered.");
                set.Roots.Add(name, root);
            }
            return new Registration(owner, name, root, set);
        }

        internal static Control Resolve(Control owner, string name)
        {
            if (owner == null || string.IsNullOrWhiteSpace(name) || !Sets.TryGetValue(owner, out var set)) return null;
            lock (set.Gate) return set.Roots.TryGetValue(name, out var root) ? root : null;
        }

        internal static IReadOnlyList<(string Name, Control Root)> Snapshot(Control owner)
        {
            if (owner == null || !Sets.TryGetValue(owner, out var set)) return Array.Empty<(string, Control)>();
            lock (set.Gate) return set.Roots.Select(pair => (pair.Key, pair.Value)).ToArray();
        }

        private sealed class Registration(Control owner, string name, Control root, RootSet set) : IDisposable
        {
            private Control _owner = owner;
            public void Dispose()
            {
                var current = Interlocked.Exchange(ref _owner, null);
                if (current == null) return;
                lock (set.Gate)
                    if (set.Roots.TryGetValue(name, out var registered) && ReferenceEquals(registered, root))
                        set.Roots.Remove(name);
            }
        }
    }
}
