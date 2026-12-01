using UnityEditor;
using UnityEngine;

namespace GameCI.EditorTools.HotRunner
{
    /// <summary>
    /// Persistent settings for the hot runner worker. Uses ScriptableSingleton with
    /// FilePathAttribute for automatic serialization to the user's Preferences folder.
    /// </summary>
    [FilePath("GameCI/HotRunnerSettings.asset", FilePathAttribute.Location.PreferencesFolder)]
    public class HotRunnerSettings : ScriptableSingleton<HotRunnerSettings>
    {
        [SerializeField] private bool _enabled;
        [SerializeField] private string _transport = "file-based";
        // Network transports bind to loopback by default. Exposing an unauthenticated
        // build endpoint to the LAN is unsafe; users must explicitly opt into it.
        [SerializeField] private string _host = "127.0.0.1";
        [SerializeField] private int _port = 9090;
        [SerializeField] private int _healthCheckIntervalSeconds = 30;
        [SerializeField] private int _maxIdleTimeSeconds = 3600;
        [SerializeField] private int _maxJobsBeforeRecycle = 100;
        [SerializeField] private bool _autoStartOnDomainReload = true;
        [SerializeField] private string _runnerId = "";
        [SerializeField] private string _fileBasedWatchDirectory = "";

        public bool Enabled
        {
            get => _enabled;
            set { _enabled = value; Save(true); }
        }

        public string Transport
        {
            get => _transport;
            set { _transport = value; Save(true); }
        }

        public string Host
        {
            get => _host;
            set { _host = value; Save(true); }
        }

        public int Port
        {
            get => _port;
            set { _port = value; Save(true); }
        }

        public int HealthCheckIntervalSeconds
        {
            get => _healthCheckIntervalSeconds;
            set { _healthCheckIntervalSeconds = value; Save(true); }
        }

        public int MaxIdleTimeSeconds
        {
            get => _maxIdleTimeSeconds;
            set { _maxIdleTimeSeconds = value; Save(true); }
        }

        public int MaxJobsBeforeRecycle
        {
            get => _maxJobsBeforeRecycle;
            set { _maxJobsBeforeRecycle = value; Save(true); }
        }

        public bool AutoStartOnDomainReload
        {
            get => _autoStartOnDomainReload;
            set { _autoStartOnDomainReload = value; Save(true); }
        }

        public string RunnerId
        {
            get
            {
                if (string.IsNullOrEmpty(_runnerId))
                {
                    _runnerId = $"hr-{System.Guid.NewGuid().ToString().Substring(0, 8)}";
                    Save(true);
                }
                return _runnerId;
            }
        }

        /// <summary>
        /// Custom watch directory for file-based transport. When empty, uses the system temp directory.
        /// </summary>
        public string FileBasedWatchDirectory
        {
            get => _fileBasedWatchDirectory;
            set { _fileBasedWatchDirectory = value; Save(true); }
        }

        /// <summary>
        /// Regenerates the runner ID. Useful when cloning a runner configuration
        /// to avoid ID collisions.
        /// </summary>
        public void RegenerateRunnerId()
        {
            _runnerId = $"hr-{System.Guid.NewGuid().ToString().Substring(0, 8)}";
            Save(true);
        }
    }
}
