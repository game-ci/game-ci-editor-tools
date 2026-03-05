using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace GameCI.EditorTools.Windows
{
    public class CacheInspector : EditorWindow
    {
        [MenuItem("Window/Game CI/Cache Inspector")]
        public static void ShowWindow()
        {
            var window = GetWindow<CacheInspector>("Cache Inspector");
            window.minSize = new Vector2(450, 350);
        }

        private struct CacheEntry
        {
            public string name;
            public string path;
            public long sizeBytes;
            public DateTime lastModified;
            public string type; // "Library", "LFS", "Build"
        }

        private struct CacheLocation
        {
            public string label;
            public string path;
            public bool exists;
            public List<CacheEntry> entries;
            public long totalSize;
        }

        private List<CacheLocation> _locations = new List<CacheLocation>();
        private Vector2 _scrollPos;
        private bool _isScanning = false;
        private string _customCachePath = "";
        private Dictionary<string, bool> _foldouts = new Dictionary<string, bool>();

        private void OnEnable()
        {
            ScanCacheLocations();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Cache Inspector", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "View and manage Game CI build caches. Caches store Unity Library folders, LFS objects, and build artifacts to speed up subsequent builds.",
                MessageType.Info);
            EditorGUILayout.Space(4);

            EditorGUILayout.BeginHorizontal();
            _customCachePath = EditorGUILayout.TextField("Custom Cache Path", _customCachePath);
            if (GUILayout.Button("Browse", GUILayout.Width(60)))
            {
                var selected = EditorUtility.OpenFolderPanel("Select Cache Directory", _customCachePath, "");
                if (!string.IsNullOrEmpty(selected))
                    _customCachePath = selected;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginDisabledGroup(_isScanning);
            if (GUILayout.Button(_isScanning ? "Scanning..." : "Scan All Caches"))
            {
                ScanCacheLocations();
            }
            EditorGUI.EndDisabledGroup();

            if (GUILayout.Button("Purge All", GUILayout.Width(80)))
            {
                if (EditorUtility.DisplayDialog("Purge All Caches",
                    "This will delete all Game CI cache data. Builds will need to re-download caches.\n\nAre you sure?",
                    "Purge", "Cancel"))
                {
                    PurgeAllCaches();
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8);

            if (_locations.Count == 0 && !_isScanning)
            {
                EditorGUILayout.HelpBox(
                    "No cache locations found.\n\n" +
                    "Caches are created when you run builds with caching enabled. Default locations:\n" +
                    "  .game-ci/cache/ (project-local)\n" +
                    "  $RUNNER_TEMP/game-ci-cache/ (CI runner)\n" +
                    "  /data/cache/ (container builds)",
                    MessageType.Info);
                return;
            }

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            foreach (var location in _locations)
            {
                DrawCacheLocation(location);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawCacheLocation(CacheLocation location)
        {
            if (!_foldouts.ContainsKey(location.path))
                _foldouts[location.path] = true;

            var header = $"{location.label} -- {FormatSize(location.totalSize)} ({location.entries.Count} entries)";
            _foldouts[location.path] = EditorGUILayout.Foldout(_foldouts[location.path], header, true);

            if (!_foldouts[location.path]) return;

            EditorGUI.indentLevel++;

            if (!location.exists)
            {
                EditorGUILayout.LabelField("Path does not exist", EditorStyles.miniLabel);
                EditorGUI.indentLevel--;
                return;
            }

            EditorGUILayout.LabelField($"Path: {location.path}", EditorStyles.miniLabel);
            EditorGUILayout.Space(2);

            foreach (var entry in location.entries.OrderByDescending(e => e.lastModified))
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);

                var age = DateTime.Now - entry.lastModified;
                var ageStr = age.TotalDays >= 1 ? $"{(int)age.TotalDays}d ago" :
                             age.TotalHours >= 1 ? $"{(int)age.TotalHours}h ago" :
                             $"{(int)age.TotalMinutes}m ago";

                EditorGUILayout.LabelField($"[{entry.type}] {entry.name}", GUILayout.MinWidth(200));
                EditorGUILayout.LabelField(FormatSize(entry.sizeBytes), EditorStyles.miniLabel, GUILayout.Width(80));
                EditorGUILayout.LabelField(ageStr, EditorStyles.miniLabel, GUILayout.Width(70));

                if (GUILayout.Button("Delete", GUILayout.Width(55)))
                {
                    if (EditorUtility.DisplayDialog("Delete Cache Entry",
                        $"Delete {entry.name}?\n\nPath: {entry.path}\nSize: {FormatSize(entry.sizeBytes)}",
                        "Delete", "Cancel"))
                    {
                        try
                        {
                            if (Directory.Exists(entry.path))
                                Directory.Delete(entry.path, true);
                            else if (File.Exists(entry.path))
                                File.Delete(entry.path);
                            ScanCacheLocations();
                        }
                        catch (Exception ex)
                        {
                            Debug.LogError($"[GameCI] Failed to delete cache entry: {ex.Message}");
                        }
                    }
                }

                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button($"Purge {location.label}", GUILayout.Width(150)))
            {
                if (EditorUtility.DisplayDialog("Purge Cache Location",
                    $"Delete all entries in {location.label}?\n\nPath: {location.path}",
                    "Purge", "Cancel"))
                {
                    PurgeCacheLocation(location.path);
                }
            }
            if (GUILayout.Button("Open Folder", GUILayout.Width(100)))
            {
                EditorUtility.RevealInFinder(location.path);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUI.indentLevel--;
            EditorGUILayout.Space(4);
        }

        private void ScanCacheLocations()
        {
            _isScanning = true;
            _locations.Clear();

            var projectRoot = Path.GetDirectoryName(Application.dataPath);

            // Default local cache location
            ScanLocation("Project Cache", Path.Combine(projectRoot, ".game-ci", "cache"));

            // Runner temp cache
            var runnerTemp = Environment.GetEnvironmentVariable("RUNNER_TEMP");
            if (!string.IsNullOrEmpty(runnerTemp))
            {
                ScanLocation("Runner Cache", Path.Combine(runnerTemp, "game-ci-cache"));
            }

            // Container cache (unlikely in editor, but check)
            if (Directory.Exists("/data/cache"))
            {
                ScanLocation("Container Cache", "/data/cache");
            }

            // Custom path
            if (!string.IsNullOrEmpty(_customCachePath) && Directory.Exists(_customCachePath))
            {
                ScanLocation("Custom", _customCachePath);
            }

            _isScanning = false;
        }

        private void ScanLocation(string label, string basePath)
        {
            var location = new CacheLocation
            {
                label = label,
                path = basePath,
                exists = Directory.Exists(basePath),
                entries = new List<CacheEntry>(),
                totalSize = 0,
            };

            if (!location.exists)
            {
                _locations.Add(location);
                return;
            }

            try
            {
                foreach (var dir in Directory.GetDirectories(basePath))
                {
                    var dirName = Path.GetFileName(dir);

                    // Scan for Library, LFS, and Build subdirectories
                    ScanSubdir(location.entries, dir, "Library", "Library");
                    ScanSubdir(location.entries, dir, "lfs", "LFS");
                    ScanSubdir(location.entries, dir, "build", "Build");

                    // If no subdirs found, treat the directory itself as an entry
                    if (!Directory.Exists(Path.Combine(dir, "Library")) &&
                        !Directory.Exists(Path.Combine(dir, "lfs")) &&
                        !Directory.Exists(Path.Combine(dir, "build")))
                    {
                        var size = GetDirectorySize(dir);
                        location.entries.Add(new CacheEntry
                        {
                            name = dirName,
                            path = dir,
                            sizeBytes = size,
                            lastModified = Directory.GetLastWriteTime(dir),
                            type = "Unknown",
                        });
                    }
                }

                // Also scan for tar files at root
                foreach (var file in Directory.GetFiles(basePath, "*.tar*"))
                {
                    var fi = new FileInfo(file);
                    location.entries.Add(new CacheEntry
                    {
                        name = fi.Name,
                        path = file,
                        sizeBytes = fi.Length,
                        lastModified = fi.LastWriteTime,
                        type = fi.Name.StartsWith("lib") ? "Library" : fi.Name.StartsWith("build") ? "Build" : "Archive",
                    });
                }

                location.totalSize = location.entries.Sum(e => e.sizeBytes);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameCI] Failed to scan cache at {basePath}: {ex.Message}");
            }

            _locations.Add(location);
        }

        private void ScanSubdir(List<CacheEntry> entries, string parentDir, string subdirName, string type)
        {
            var path = Path.Combine(parentDir, subdirName);
            if (!Directory.Exists(path)) return;

            var size = GetDirectorySize(path);
            entries.Add(new CacheEntry
            {
                name = $"{Path.GetFileName(parentDir)}/{subdirName}",
                path = path,
                sizeBytes = size,
                lastModified = Directory.GetLastWriteTime(path),
                type = type,
            });
        }

        private long GetDirectorySize(string path)
        {
            try
            {
                return new DirectoryInfo(path)
                    .EnumerateFiles("*", SearchOption.AllDirectories)
                    .Sum(f => f.Length);
            }
            catch
            {
                return 0;
            }
        }

        private void PurgeCacheLocation(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                    Debug.Log($"[GameCI] Purged cache at {path}");
                }
                ScanCacheLocations();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[GameCI] Failed to purge cache: {ex.Message}");
            }
        }

        private void PurgeAllCaches()
        {
            foreach (var location in _locations.Where(l => l.exists))
            {
                PurgeCacheLocation(location.path);
            }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
            if (bytes >= 1_048_576) return $"{bytes / 1_048_576.0:F1} MB";
            if (bytes >= 1024) return $"{bytes / 1024.0:F1} KB";
            return $"{bytes} B";
        }
    }
}
