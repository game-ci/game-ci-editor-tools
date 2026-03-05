using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace GameCI.EditorTools.Windows
{
    public class GitHubActionsPanel : EditorWindow
    {
        [MenuItem("Window/Game CI/GitHub Actions Status")]
        public static void ShowWindow()
        {
            var window = GetWindow<GitHubActionsPanel>("GitHub Actions");
            window.minSize = new Vector2(500, 400);
        }

        private struct WorkflowRun
        {
            public string id;
            public string name;
            public string status;
            public string conclusion;
            public string branch;
            public string duration;
            public string url;
            public string createdAt;
        }

        private List<WorkflowRun> _runs = new List<WorkflowRun>();
        private bool _isLoading = false;
        private string _errorMessage = "";
        private Vector2 _scrollPos;
        private bool _ghAvailable = false;
        private bool _checkedGh = false;
        private int _limit = 10;
        private string _lastRefresh = "Never";

        private void OnEnable()
        {
            CheckGhAvailability();
        }

        private async void CheckGhAvailability()
        {
            try
            {
                var result = await GameCI.EditorTools.Utilities.EditorSystem.RunProcessAsync("gh --version");
                _ghAvailable = result.Item1 == 0;
                _checkedGh = true;
                if (_ghAvailable)
                {
                    await RefreshRuns();
                }
                Repaint();
            }
            catch
            {
                _ghAvailable = false;
                _checkedGh = true;
                Repaint();
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("GitHub Actions Status", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            if (!_checkedGh)
            {
                EditorGUILayout.HelpBox("Checking for GitHub CLI (gh)...", MessageType.Info);
                return;
            }

            if (!_ghAvailable)
            {
                EditorGUILayout.HelpBox(
                    "GitHub CLI (gh) is not installed or not authenticated.\n\n" +
                    "Install: https://cli.github.com\n" +
                    "Then run: gh auth login",
                    MessageType.Warning);
                if (GUILayout.Button("Retry"))
                {
                    _checkedGh = false;
                    CheckGhAvailability();
                }
                return;
            }

            EditorGUILayout.BeginHorizontal();
            _limit = EditorGUILayout.IntField("Show runs", _limit);
            _limit = Mathf.Clamp(_limit, 1, 50);

            EditorGUI.BeginDisabledGroup(_isLoading);
            if (GUILayout.Button(_isLoading ? "Loading..." : "Refresh", GUILayout.Width(80)))
            {
                RefreshRunsAndRepaint();
            }
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField($"Last refresh: {_lastRefresh}", EditorStyles.miniLabel);
            EditorGUILayout.Space(4);

            if (!string.IsNullOrEmpty(_errorMessage))
            {
                EditorGUILayout.HelpBox(_errorMessage, MessageType.Error);
            }

            if (_runs.Count == 0 && !_isLoading)
            {
                EditorGUILayout.HelpBox("No workflow runs found. Is this repository connected to GitHub?", MessageType.Info);
                return;
            }

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            foreach (var run in _runs)
            {
                DrawRunEntry(run);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawRunEntry(WorkflowRun run)
        {
            var bgColor = GUI.backgroundColor;

            if (run.conclusion == "success") GUI.backgroundColor = new Color(0.2f, 0.6f, 0.2f, 0.3f);
            else if (run.conclusion == "failure") GUI.backgroundColor = new Color(0.7f, 0.2f, 0.2f, 0.3f);
            else if (run.status == "in_progress") GUI.backgroundColor = new Color(0.7f, 0.5f, 0.1f, 0.3f);

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUI.backgroundColor = bgColor;

            EditorGUILayout.BeginHorizontal();
            var statusIcon = run.conclusion == "success" ? "[pass]" : run.conclusion == "failure" ? "[FAIL]" : "[....]";
            EditorGUILayout.LabelField($"{statusIcon} {run.name}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(run.branch, EditorStyles.miniLabel, GUILayout.Width(120));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"{run.status} | {run.duration}", EditorStyles.miniLabel);
            EditorGUILayout.LabelField(run.createdAt, EditorStyles.miniLabel, GUILayout.Width(150));
            if (GUILayout.Button("Open", GUILayout.Width(50)))
            {
                Application.OpenURL(run.url);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
        }

        private async void RefreshRunsAndRepaint()
        {
            await RefreshRuns();
            Repaint();
        }

        private async Task RefreshRuns()
        {
            _isLoading = true;
            _errorMessage = "";
            _runs.Clear();

            try
            {
                var result = await GameCI.EditorTools.Utilities.EditorSystem.RunProcessAsync(
                    $"gh run list --limit {_limit} --json databaseId,name,status,conclusion,headBranch,createdAt,updatedAt,url");

                if (result.Item1 != 0)
                {
                    _errorMessage = "Failed to fetch workflow runs. Check gh auth status.";
                    _isLoading = false;
                    return;
                }

                var json = result.Item2.Trim();
                if (string.IsNullOrEmpty(json) || json == "[]")
                {
                    _isLoading = false;
                    _lastRefresh = DateTime.Now.ToString("HH:mm:ss");
                    return;
                }

                // Simple JSON parsing without external dependencies
                ParseRunsJson(json);
                _lastRefresh = DateTime.Now.ToString("HH:mm:ss");
            }
            catch (Exception ex)
            {
                _errorMessage = $"Error: {ex.Message}";
            }

            _isLoading = false;
        }

        private void ParseRunsJson(string json)
        {
            // Minimal JSON array parsing for gh output
            // Each entry: {"databaseId":123,"name":"...","status":"...","conclusion":"...","headBranch":"...","createdAt":"...","updatedAt":"...","url":"..."}
            try
            {
                var entries = json.Split(new[] { "},{" }, StringSplitOptions.None);
                foreach (var rawEntry in entries)
                {
                    var entry = rawEntry.Trim().TrimStart('[', '{').TrimEnd(']', '}');
                    var run = new WorkflowRun
                    {
                        id = ExtractJsonValue(entry, "databaseId"),
                        name = ExtractJsonValue(entry, "name"),
                        status = ExtractJsonValue(entry, "status"),
                        conclusion = ExtractJsonValue(entry, "conclusion"),
                        branch = ExtractJsonValue(entry, "headBranch"),
                        url = ExtractJsonValue(entry, "url"),
                        createdAt = FormatDate(ExtractJsonValue(entry, "createdAt")),
                        duration = CalculateDuration(ExtractJsonValue(entry, "createdAt"), ExtractJsonValue(entry, "updatedAt")),
                    };
                    _runs.Add(run);
                }
            }
            catch (Exception ex)
            {
                _errorMessage = $"Failed to parse response: {ex.Message}";
            }
        }

        private static string ExtractJsonValue(string json, string key)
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

            // Numeric or null
            var endIdx = trimmed.IndexOfAny(new[] { ',', '}', ']' });
            return endIdx > 0 ? trimmed.Substring(0, endIdx).Trim() : trimmed.Trim();
        }

        private static string FormatDate(string isoDate)
        {
            if (DateTime.TryParse(isoDate, out var dt))
                return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            return isoDate;
        }

        private static string CalculateDuration(string startIso, string endIso)
        {
            if (DateTime.TryParse(startIso, out var start) && DateTime.TryParse(endIso, out var end))
            {
                var span = end - start;
                if (span.TotalHours >= 1) return $"{span.Hours}h {span.Minutes}m";
                if (span.TotalMinutes >= 1) return $"{span.Minutes}m {span.Seconds}s";
                return $"{span.Seconds}s";
            }
            return "";
        }
    }
}
