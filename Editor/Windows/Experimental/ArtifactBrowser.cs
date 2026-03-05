using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace GameCI.EditorTools.Windows.Experimental
{
    public class ArtifactBrowser : EditorWindow
    {
        [MenuItem("Window/Game CI/Experimental/Artifact Browser")]
        public static void ShowWindow()
        {
            var window = GetWindow<ArtifactBrowser>("Artifact Browser");
            window.minSize = new Vector2(500, 400);
        }

        private enum StorageBackend { Local, Rclone, S3 }

        [Serializable]
        private struct ArtifactEntry
        {
            public string name;
            public string path;
            public string type;
            public long sizeBytes;
            public string modified;
            public bool isDirectory;
        }

        private StorageBackend _backend = StorageBackend.Local;
        private string _storagePath = "";
        private string _rcloneRemote = "";
        private string _s3Bucket = "";
        private string _currentPath = "";
        private List<ArtifactEntry> _entries = new List<ArtifactEntry>();
        private Vector2 _scrollPos;
        private bool _isLoading = false;
        private string _errorMessage = "";
        private Stack<string> _pathHistory = new Stack<string>();
        private bool _rcloneAvailable = false;
        private bool _checkedRclone = false;
        private Texture2D _previewTexture = null;
        private string _previewPath = "";
        private string _textPreview = "";

        private void OnEnable()
        {
            // Default to local project cache
            var projectRoot = Path.GetDirectoryName(Application.dataPath);
            _storagePath = Path.Combine(projectRoot, ".game-ci", "cache");
            CheckRcloneAvailability();
        }

        private async void CheckRcloneAvailability()
        {
            try
            {
                var result = await GameCI.EditorTools.Utilities.EditorSystem.RunProcessAsync("rclone", "--version");
                _rcloneAvailable = result.Item1 == 0;
            }
            catch
            {
                _rcloneAvailable = false;
            }
            _checkedRclone = true;
            Repaint();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Artifact Browser", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "EXPERIMENTAL: Browse build artifacts from local storage or rclone-backed remotes. " +
                "Requires the Generic Artifact System in unity-builder (not yet stable).",
                MessageType.Warning);
            EditorGUILayout.Space(4);

            DrawStorageConfig();
            EditorGUILayout.Space(4);
            DrawNavigationBar();
            EditorGUILayout.Space(4);

            EditorGUILayout.BeginHorizontal();

            // File list (left panel)
            EditorGUILayout.BeginVertical(GUILayout.Width(position.width * 0.6f));
            DrawFileList();
            EditorGUILayout.EndVertical();

            // Preview panel (right panel)
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(position.width * 0.35f));
            DrawPreviewPanel();
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndHorizontal();
        }

        private void DrawStorageConfig()
        {
            EditorGUILayout.BeginHorizontal();
            _backend = (StorageBackend)EditorGUILayout.EnumPopup("Storage", _backend, GUILayout.Width(250));

            switch (_backend)
            {
                case StorageBackend.Local:
                    _storagePath = EditorGUILayout.TextField(_storagePath);
                    if (GUILayout.Button("Browse", GUILayout.Width(60)))
                    {
                        var selected = EditorUtility.OpenFolderPanel("Select Storage Directory", _storagePath, "");
                        if (!string.IsNullOrEmpty(selected))
                        {
                            _storagePath = selected;
                            _currentPath = "";
                            Browse("");
                        }
                    }
                    break;

                case StorageBackend.Rclone:
                    if (!_rcloneAvailable && _checkedRclone)
                    {
                        EditorGUILayout.LabelField("rclone not found", EditorStyles.miniLabel);
                    }
                    else
                    {
                        _rcloneRemote = EditorGUILayout.TextField(_rcloneRemote);
                    }
                    break;

                case StorageBackend.S3:
                    _s3Bucket = EditorGUILayout.TextField(_s3Bucket);
                    break;
            }

            EditorGUI.BeginDisabledGroup(_isLoading);
            if (GUILayout.Button("Go", GUILayout.Width(40)))
            {
                _currentPath = "";
                _pathHistory.Clear();
                Browse("");
            }
            EditorGUI.EndDisabledGroup();

            EditorGUILayout.EndHorizontal();

            if (_backend == StorageBackend.Rclone && !_rcloneAvailable && _checkedRclone)
            {
                EditorGUILayout.HelpBox(
                    "rclone is not installed. Install from https://rclone.org\n\n" +
                    "rclone supports 70+ storage backends (S3, GCS, Azure, WebDAV, SFTP, etc.)",
                    MessageType.Warning);
            }
        }

        private void DrawNavigationBar()
        {
            EditorGUILayout.BeginHorizontal();

            EditorGUI.BeginDisabledGroup(_pathHistory.Count == 0);
            if (GUILayout.Button("\u2190 Back", GUILayout.Width(60)))
            {
                if (_pathHistory.Count > 0)
                {
                    _currentPath = _pathHistory.Pop();
                    Browse(_currentPath);
                }
            }
            EditorGUI.EndDisabledGroup();

            EditorGUILayout.LabelField(string.IsNullOrEmpty(_currentPath) ? "/" : _currentPath, EditorStyles.toolbarTextField);

            if (GUILayout.Button("\u21BB", GUILayout.Width(25)))
            {
                Browse(_currentPath);
            }

            EditorGUILayout.EndHorizontal();
        }

        private void DrawFileList()
        {
            if (!string.IsNullOrEmpty(_errorMessage))
            {
                EditorGUILayout.HelpBox(_errorMessage, MessageType.Error);
                return;
            }

            if (_isLoading)
            {
                EditorGUILayout.HelpBox("Loading...", MessageType.Info);
                return;
            }

            if (_entries.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    "No artifacts found at this location.\n\nClick 'Go' to browse the configured storage path.",
                    MessageType.Info);
                return;
            }

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            // Directories first, then files
            var sorted = _entries.OrderByDescending(e => e.isDirectory).ThenBy(e => e.name);

            foreach (var entry in sorted)
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);

                var icon = entry.isDirectory ? "\uD83D\uDCC1" : GetFileIcon(entry.name);
                var label = entry.isDirectory ? $"{icon} {entry.name}/" : $"{icon} {entry.name}";

                if (GUILayout.Button(label, EditorStyles.label, GUILayout.MinWidth(200)))
                {
                    if (entry.isDirectory)
                    {
                        _pathHistory.Push(_currentPath);
                        _currentPath = string.IsNullOrEmpty(_currentPath) ? entry.name : $"{_currentPath}/{entry.name}";
                        Browse(_currentPath);
                    }
                    else
                    {
                        SelectFile(entry);
                    }
                }

                if (!entry.isDirectory)
                {
                    EditorGUILayout.LabelField(FormatSize(entry.sizeBytes), EditorStyles.miniLabel, GUILayout.Width(70));
                }
                EditorGUILayout.LabelField(entry.modified, EditorStyles.miniLabel, GUILayout.Width(100));

                if (!entry.isDirectory)
                {
                    if (GUILayout.Button("Save", GUILayout.Width(45)))
                    {
                        DownloadFile(entry);
                    }
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawPreviewPanel()
        {
            EditorGUILayout.LabelField("Preview", EditorStyles.boldLabel);

            if (_previewTexture != null)
            {
                var previewRect = GUILayoutUtility.GetRect(200, 200);
                GUI.DrawTexture(previewRect, _previewTexture, ScaleMode.ScaleToFit);
                EditorGUILayout.LabelField(_previewPath, EditorStyles.miniLabel);
            }
            else if (!string.IsNullOrEmpty(_textPreview))
            {
                EditorGUILayout.LabelField(_previewPath, EditorStyles.miniLabel);
                EditorGUILayout.Space(2);
                var style = new GUIStyle(EditorStyles.textArea) { wordWrap = true, fontSize = 10 };
                EditorGUILayout.TextArea(_textPreview, style, GUILayout.MaxHeight(250));
            }
            else
            {
                EditorGUILayout.HelpBox("Select a file to preview", MessageType.None);
            }
        }

        private async void Browse(string subPath)
        {
            _isLoading = true;
            _errorMessage = "";
            _entries.Clear();
            _previewTexture = null;
            _textPreview = "";
            Repaint();

            try
            {
                switch (_backend)
                {
                    case StorageBackend.Local:
                        BrowseLocal(subPath);
                        break;
                    case StorageBackend.Rclone:
                        await BrowseRclone(subPath);
                        break;
                    case StorageBackend.S3:
                        await BrowseS3(subPath);
                        break;
                }
            }
            catch (Exception ex)
            {
                _errorMessage = $"Browse failed: {ex.Message}";
            }

            _isLoading = false;
            Repaint();
        }

        private void BrowseLocal(string subPath)
        {
            var fullPath = string.IsNullOrEmpty(subPath)
                ? _storagePath
                : Path.Combine(_storagePath, subPath);

            if (!Directory.Exists(fullPath))
            {
                _errorMessage = $"Directory does not exist: {fullPath}";
                return;
            }

            foreach (var dir in Directory.GetDirectories(fullPath))
            {
                _entries.Add(new ArtifactEntry
                {
                    name = Path.GetFileName(dir),
                    path = dir,
                    isDirectory = true,
                    modified = Directory.GetLastWriteTime(dir).ToString("yyyy-MM-dd"),
                });
            }

            foreach (var file in Directory.GetFiles(fullPath))
            {
                var fi = new FileInfo(file);
                _entries.Add(new ArtifactEntry
                {
                    name = fi.Name,
                    path = file,
                    sizeBytes = fi.Length,
                    isDirectory = false,
                    modified = fi.LastWriteTime.ToString("yyyy-MM-dd"),
                    type = fi.Extension.TrimStart('.'),
                });
            }
        }

        private async Task BrowseRclone(string subPath)
        {
            if (!_rcloneAvailable)
            {
                _errorMessage = "rclone is not installed";
                return;
            }

            if (string.IsNullOrEmpty(_rcloneRemote))
            {
                _errorMessage = "Enter an rclone remote (e.g., myremote:bucket/path)";
                return;
            }

            var remotePath = string.IsNullOrEmpty(subPath) ? _rcloneRemote : $"{_rcloneRemote}/{subPath}";
            var result = await GameCI.EditorTools.Utilities.EditorSystem.RunProcessAsync(
                "rclone", $"lsjson \"{remotePath}\"");

            if (result.Item1 != 0)
            {
                _errorMessage = $"rclone lsjson failed. Check remote configuration.\n\nTry: rclone lsd {_rcloneRemote}";
                return;
            }

            // Parse rclone lsjson output (simplified)
            var json = result.Item2.Trim();
            if (string.IsNullOrEmpty(json) || json == "[]") return;

            ParseRcloneJson(json);
        }

        private async Task BrowseS3(string subPath)
        {
            if (string.IsNullOrEmpty(_s3Bucket))
            {
                _errorMessage = "Enter an S3 bucket (e.g., s3://my-bucket/prefix)";
                return;
            }

            var s3Path = string.IsNullOrEmpty(subPath) ? _s3Bucket : $"{_s3Bucket}/{subPath}";
            var result = await GameCI.EditorTools.Utilities.EditorSystem.RunProcessAsync(
                "aws", $"s3 ls \"{s3Path}/\" --human-readable");

            if (result.Item1 != 0)
            {
                _errorMessage = "AWS CLI failed. Check credentials and bucket path.\n\nTry: aws s3 ls " + _s3Bucket;
                return;
            }

            ParseS3Output(result.Item2);
        }

        private void ParseRcloneJson(string json)
        {
            // Minimal parsing for rclone lsjson output
            try
            {
                var items = json.Split(new[] { "},{" }, StringSplitOptions.None);
                foreach (var rawItem in items)
                {
                    var item = rawItem.TrimStart('[', '{').TrimEnd(']', '}');
                    var isDir = item.Contains("\"IsDir\":true");
                    var name = ExtractJsonStringValue(item, "Name");
                    var sizeStr = ExtractJsonStringValue(item, "Size");
                    long.TryParse(sizeStr, out var size);

                    _entries.Add(new ArtifactEntry
                    {
                        name = name,
                        path = name,
                        isDirectory = isDir,
                        sizeBytes = size,
                        modified = ExtractJsonStringValue(item, "ModTime"),
                    });
                }
            }
            catch (Exception ex)
            {
                _errorMessage = $"Failed to parse rclone output: {ex.Message}";
            }
        }

        private void ParseS3Output(string output)
        {
            foreach (var line in output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                if (trimmed.StartsWith("PRE "))
                {
                    var dirName = trimmed.Substring(4).TrimEnd('/');
                    _entries.Add(new ArtifactEntry { name = dirName, path = dirName, isDirectory = true });
                }
                else
                {
                    // Parse: 2024-01-15 10:30:00   1.2 GiB filename
                    var parts = trimmed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 4)
                    {
                        var fileName = parts[parts.Length - 1];
                        _entries.Add(new ArtifactEntry
                        {
                            name = fileName,
                            path = fileName,
                            isDirectory = false,
                            modified = $"{parts[0]} {parts[1]}",
                        });
                    }
                }
            }
        }

        private void SelectFile(ArtifactEntry entry)
        {
            _previewTexture = null;
            _textPreview = "";
            _previewPath = entry.name;

            if (_backend != StorageBackend.Local) return;

            var ext = Path.GetExtension(entry.path).ToLower();

            // Image preview
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".tga")
            {
                try
                {
                    var bytes = File.ReadAllBytes(entry.path);
                    _previewTexture = new Texture2D(2, 2);
                    _previewTexture.LoadImage(bytes);
                }
                catch (Exception ex)
                {
                    _textPreview = $"Failed to load image: {ex.Message}";
                }
                Repaint();
                return;
            }

            // Text preview
            if (ext == ".json" || ext == ".xml" || ext == ".yml" || ext == ".yaml" || ext == ".txt" || ext == ".log" || ext == ".csv")
            {
                try
                {
                    var content = File.ReadAllText(entry.path);
                    _textPreview = content.Length > 5000 ? content.Substring(0, 5000) + "\n\n... (truncated)" : content;
                }
                catch (Exception ex)
                {
                    _textPreview = $"Failed to read file: {ex.Message}";
                }
                Repaint();
                return;
            }

            _textPreview = $"Name: {entry.name}\nSize: {FormatSize(entry.sizeBytes)}\nType: {ext}\nModified: {entry.modified}";
            Repaint();
        }

        private void DownloadFile(ArtifactEntry entry)
        {
            var savePath = EditorUtility.SaveFilePanel("Save Artifact", "", entry.name, "");
            if (string.IsNullOrEmpty(savePath)) return;

            if (_backend == StorageBackend.Local)
            {
                try
                {
                    File.Copy(entry.path, savePath, true);
                    Debug.Log($"[GameCI] Artifact saved to {savePath}");
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[GameCI] Failed to save artifact: {ex.Message}");
                }
            }
            else
            {
                Debug.Log("[GameCI] Remote artifact download not yet implemented");
            }
        }

        private static string ExtractJsonStringValue(string json, string key)
        {
            var searchKey = $"\"{key}\":";
            var idx = json.IndexOf(searchKey, StringComparison.Ordinal);
            if (idx < 0) return "";

            var valueStart = idx + searchKey.Length;
            var trimmed = json.Substring(valueStart).TrimStart();

            if (trimmed.StartsWith("\""))
            {
                var endQuote = trimmed.IndexOf('"', 1);
                return endQuote > 0 ? trimmed.Substring(1, endQuote - 1) : "";
            }

            var endIdx = trimmed.IndexOfAny(new[] { ',', '}', ']' });
            return endIdx > 0 ? trimmed.Substring(0, endIdx).Trim() : trimmed.Trim();
        }

        private string GetFileIcon(string filename)
        {
            var ext = Path.GetExtension(filename).ToLower();
            switch (ext)
            {
                case ".tar": case ".lz4": case ".gz": case ".zip": return "\uD83D\uDCE6";
                case ".json": case ".xml": case ".yml": case ".yaml": return "\uD83D\uDCC4";
                case ".png": case ".jpg": case ".jpeg": case ".bmp": return "\uD83D\uDDBC";
                case ".log": case ".txt": return "\uD83D\uDCDD";
                case ".exe": case ".app": return "\u2699";
                default: return "\uD83D\uDCCE";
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
