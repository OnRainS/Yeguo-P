using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace YeGuo.Light.Core
{
    public interface ILightModule
    {
        string Id { get; }
        void Start(IModuleContext context);
        void Stop();
    }

    // Explicit capabilities only: modules cannot access raw sockets or an unrestricted service locator.
    public interface IModuleContext
    {
        IReadOnlyDictionary<string, string> Settings { get; }
        void Log(string message);
    }

    // Optional dependency declaration; old ILightModule implementations remain source-compatible.
    public interface IModuleDependencies
    {
        IEnumerable<string> Dependencies { get; }
    }

    public interface IModuleMetadata
    {
        string Version { get; }
        string MinimumHostVersion { get; }
        IEnumerable<string> RequestedCapabilities { get; }
    }

    public sealed class ModuleHost : IDisposable
    {
        private readonly Dictionary<string, ILightModule> _modules =
            new Dictionary<string, ILightModule>(StringComparer.Ordinal);
        private readonly List<ILightModule> _running = new List<ILightModule>();
        private readonly IModuleContext _context;
        private readonly HashSet<string> _allowedCapabilities;
        public const string HostApiVersion = "1.0.0";
        private bool _started;
        private bool _disposed;

        public ModuleHost(IModuleContext context, IEnumerable<string> allowedCapabilities = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _allowedCapabilities = new HashSet<string>(
                allowedCapabilities ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        }

        private static Version ParseVersion(string value)
        {
            Version version;
            if (string.IsNullOrWhiteSpace(value) || !Version.TryParse(value, out version) ||
                version.Major < 0 || version.Minor < 0 || version.Build < 0)
                throw new InvalidOperationException("Invalid module/host API version: " + value);
            return version;
        }

        public void Register(ILightModule module)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ModuleHost));
            if (_started) throw new InvalidOperationException("Registration is closed after startup.");
            if (module == null || string.IsNullOrWhiteSpace(module.Id))
                throw new ArgumentException("Module ID is required.", nameof(module));
            if (_modules.ContainsKey(module.Id)) throw new InvalidOperationException("Duplicate module: " + module.Id);
            var metadata = module as IModuleMetadata;
            if (metadata != null)
            {
                ParseVersion(metadata.Version);
                var min = ParseVersion(metadata.MinimumHostVersion);
                if (min.CompareTo(ParseVersion(HostApiVersion)) > 0)
                    throw new InvalidOperationException("Module requires newer host API: " + module.Id);
                var requested = new HashSet<string>(StringComparer.Ordinal);
                foreach (var capability in metadata.RequestedCapabilities ?? Enumerable.Empty<string>())
                {
                    if (string.IsNullOrWhiteSpace(capability) || !requested.Add(capability))
                        throw new InvalidOperationException("Invalid or duplicate capability for " + module.Id);
                    if (!_allowedCapabilities.Contains(capability))
                        throw new InvalidOperationException("Capability not granted to " + module.Id + ": " + capability);
                }
            }
            _modules.Add(module.Id, module);
        }

        public IReadOnlyCollection<string> RegisteredIds
        {
            get { return new ReadOnlyCollection<string>(_modules.Keys.OrderBy(x => x, StringComparer.Ordinal).ToList()); }
        }

        private List<ILightModule> ResolveStartOrder()
        {
            var result = new List<ILightModule>();
            var marks = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var id in _modules.Keys)
                Visit(id, marks, result);
            return result;
        }

        private void Visit(string id, Dictionary<string, int> marks, List<ILightModule> result)
        {
            int mark;
            if (marks.TryGetValue(id, out mark))
            {
                if (mark == 1) throw new InvalidOperationException("Module dependency cycle at: " + id);
                return;
            }
            marks[id] = 1;
            var module = _modules[id];
            var declared = module as IModuleDependencies;
            if (declared != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var dep in declared.Dependencies ?? Enumerable.Empty<string>())
                {
                    if (string.IsNullOrWhiteSpace(dep) || !_modules.ContainsKey(dep))
                        throw new InvalidOperationException("Missing module dependency for " + id + ": " + dep);
                    if (!seen.Add(dep)) throw new InvalidOperationException("Duplicate dependency for " + id + ": " + dep);
                    Visit(dep, marks, result);
                }
            }
            marks[id] = 2;
            result.Add(module);
        }

        public void Start()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ModuleHost));
            if (_started) return;
            // Validate the full graph before starting even one module.
            var ordered = ResolveStartOrder();
            _started = true;
            try
            {
                foreach (var module in ordered)
                {
                    // Track before invoking Start: even a failed Start may have subscribed events.
                    _running.Add(module);
                    module.Start(_context);
                }
            }
            catch
            {
                Stop();
                throw;
            }
        }

        public void Stop()
        {
            for (int i = _running.Count - 1; i >= 0; i--)
            {
                try { _running[i].Stop(); }
                catch (Exception ex) { _context.Log("Module stop failed: " + _running[i].Id + ": " + ex.Message); }
            }
            _running.Clear();
            _started = false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            Stop();
            _disposed = true;
        }
    }

    public sealed class ModuleContext : IModuleContext
    {
        public IReadOnlyDictionary<string, string> Settings { get; private set; }
        private readonly Action<string> _log;
        public ModuleContext(IDictionary<string, string> settings, Action<string> log)
        {
            Settings = new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(settings ?? new Dictionary<string, string>(), StringComparer.Ordinal));
            _log = log ?? delegate { };
        }
        public void Log(string message) { _log(message ?? string.Empty); }
    }
}
