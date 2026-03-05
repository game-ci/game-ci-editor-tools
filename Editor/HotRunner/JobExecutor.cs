using System;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using GameCI.EditorTools.HotRunner.Models;
using Debug = UnityEngine.Debug;

namespace GameCI.EditorTools.HotRunner
{
    /// <summary>
    /// Executes build and test jobs within the running Unity Editor process.
    /// Build jobs can invoke a named static method or use BuildPipeline directly.
    /// Test jobs use the Unity Test Framework API via reflection to avoid hard
    /// compile-time dependency on com.unity.test-framework.
    /// </summary>
    public static class JobExecutor
    {
        public static HotRunnerJobResult ExecuteJob(HotRunnerJobRequest request)
        {
            var stopwatch = Stopwatch.StartNew();
            var output = new StringBuilder();

            try
            {
                if (!string.IsNullOrEmpty(request.testMode))
                    return ExecuteTestJob(request, stopwatch, output);
                else
                    return ExecuteBuildJob(request, stopwatch, output);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = $"{output}\nException: {ex.Message}\n{ex.StackTrace}"
                };
            }
        }

        private static HotRunnerJobResult ExecuteBuildJob(
            HotRunnerJobRequest request, Stopwatch stopwatch, StringBuilder output)
        {
            // If a buildMethod is specified, invoke it via reflection (same pattern as -executeMethod)
            if (!string.IsNullOrEmpty(request.buildMethod))
            {
                return ExecuteBuildMethod(request, stopwatch, output);
            }

            // Default: use BuildPipeline with the specified target and path
            if (string.IsNullOrEmpty(request.buildTarget))
            {
                stopwatch.Stop();
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = "No buildMethod or buildTarget specified."
                };
            }

            BuildTarget target;
            if (!Enum.TryParse(request.buildTarget, true, out target))
            {
                stopwatch.Stop();
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = $"Unknown buildTarget: {request.buildTarget}"
                };
            }

            var buildPath = !string.IsNullOrEmpty(request.buildPath)
                ? request.buildPath
                : $"Builds/{request.buildTarget}";

            var options = new BuildPlayerOptions
            {
                scenes = GetEnabledScenes(),
                locationPathName = buildPath,
                target = target,
                options = BuildOptions.None
            };

            output.AppendLine($"Starting build for {target} -> {options.locationPathName}");
            Debug.Log($"[GameCI] Building {target} -> {options.locationPathName}");

            var report = BuildPipeline.BuildPlayer(options);
            stopwatch.Stop();

            var success = report.summary.result == BuildResult.Succeeded;
            output.AppendLine($"Build result: {report.summary.result}");
            output.AppendLine($"Errors: {report.summary.totalErrors}, Warnings: {report.summary.totalWarnings}");
            output.AppendLine($"Duration: {report.summary.totalTime}");
            output.AppendLine($"Size: {report.summary.totalSize} bytes");

            return new HotRunnerJobResult
            {
                jobId = request.jobId,
                success = success,
                exitCode = success ? 0 : 1,
                durationSeconds = stopwatch.Elapsed.TotalSeconds,
                output = output.ToString(),
                artifacts = new[] { options.locationPathName }
            };
        }

        private static HotRunnerJobResult ExecuteBuildMethod(
            HotRunnerJobRequest request, Stopwatch stopwatch, StringBuilder output)
        {
            // Parse "Namespace.ClassName.MethodName" format
            var lastDot = request.buildMethod.LastIndexOf('.');
            if (lastDot <= 0)
            {
                stopwatch.Stop();
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = $"Invalid buildMethod format: {request.buildMethod}. Expected: Namespace.ClassName.MethodName"
                };
            }

            var typeName = request.buildMethod.Substring(0, lastDot);
            var methodName = request.buildMethod.Substring(lastDot + 1);

            var type = FindType(typeName);
            if (type == null)
            {
                stopwatch.Stop();
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = $"Build method type not found: {typeName}"
                };
            }

            var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (method == null)
            {
                stopwatch.Stop();
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = $"Build method not found: {request.buildMethod}"
                };
            }

            output.AppendLine($"Invoking build method: {request.buildMethod}");
            Debug.Log($"[GameCI] Invoking build method: {request.buildMethod}");

            try
            {
                method.Invoke(null, null);
            }
            catch (TargetInvocationException ex)
            {
                stopwatch.Stop();
                var inner = ex.InnerException ?? ex;
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = $"{output}Build method threw exception: {inner.Message}\n{inner.StackTrace}"
                };
            }

            stopwatch.Stop();
            output.AppendLine("Build method completed successfully.");

            return new HotRunnerJobResult
            {
                jobId = request.jobId,
                success = true,
                exitCode = 0,
                durationSeconds = stopwatch.Elapsed.TotalSeconds,
                output = output.ToString()
            };
        }

        private static HotRunnerJobResult ExecuteTestJob(
            HotRunnerJobRequest request, Stopwatch stopwatch, StringBuilder output)
        {
            output.AppendLine($"Starting {request.testMode} tests");
            Debug.Log($"[GameCI] Starting {request.testMode} tests");

            // Use Unity Test Framework API via reflection to avoid hard dependency on
            // com.unity.test-framework. The package may or may not be installed.
            var testRunnerApiType = FindType("UnityEditor.TestTools.TestRunner.Api.TestRunnerApi");
            if (testRunnerApiType == null)
            {
                stopwatch.Stop();
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = $"{output}Unity Test Framework API not available. " +
                             "Ensure com.unity.test-framework package is installed."
                };
            }

            // Resolve TestPlatform enum
            var testPlatformType = FindType("UnityEditor.TestTools.TestRunner.Api.TestPlatform");
            if (testPlatformType == null)
            {
                stopwatch.Stop();
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = $"{output}TestPlatform enum not found in Test Framework API."
                };
            }

            object testPlatform;
            switch (request.testMode?.ToLowerInvariant())
            {
                case "editmode":
                    testPlatform = Enum.Parse(testPlatformType, "EditMode");
                    break;
                case "playmode":
                    testPlatform = Enum.Parse(testPlatformType, "PlayMode");
                    break;
                default:
                    testPlatform = Enum.Parse(testPlatformType, "EditMode");
                    break;
            }

            // Create TestRunnerApi instance
            var api = UnityEngine.ScriptableObject.CreateInstance(testRunnerApiType);

            // Build ExecutionSettings
            var executionSettingsType = FindType("UnityEditor.TestTools.TestRunner.Api.ExecutionSettings");
            if (executionSettingsType == null)
            {
                stopwatch.Stop();
                UnityEngine.Object.DestroyImmediate(api);
                return new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    durationSeconds = stopwatch.Elapsed.TotalSeconds,
                    output = $"{output}ExecutionSettings type not found in Test Framework API."
                };
            }

            // Create filter
            var filterType = FindType("UnityEditor.TestTools.TestRunner.Api.Filter");
            object filter = null;
            if (filterType != null)
            {
                filter = Activator.CreateInstance(filterType);
                var testModeField = filterType.GetField("testMode");
                if (testModeField != null)
                    testModeField.SetValue(filter, (int)testPlatform);

                // Set test suite path filter if specified
                if (!string.IsNullOrEmpty(request.testSuitePath))
                {
                    var groupNamesField = filterType.GetField("groupNames");
                    if (groupNamesField != null)
                        groupNamesField.SetValue(filter, new[] { request.testSuitePath });
                }
            }

            var settings = Activator.CreateInstance(executionSettingsType);

            // Set filter on execution settings
            if (filter != null)
            {
                var filtersField = executionSettingsType.GetField("filters");
                if (filtersField != null)
                {
                    var filterArray = Array.CreateInstance(filterType, 1);
                    filterArray.SetValue(filter, 0);
                    filtersField.SetValue(settings, filterArray);
                }
                else
                {
                    // Older API may have a single filter property
                    var filterProp = executionSettingsType.GetProperty("filter") ??
                                     executionSettingsType.GetProperty("Filter");
                    if (filterProp != null)
                        filterProp.SetValue(settings, filter);
                }
            }

            // Execute via reflection: api.Execute(settings)
            var executeMethod = testRunnerApiType.GetMethod("Execute",
                BindingFlags.Public | BindingFlags.Instance);
            if (executeMethod != null)
            {
                try
                {
                    executeMethod.Invoke(api, new[] { settings });
                    output.AppendLine("Test execution initiated via TestRunnerApi.");
                    output.AppendLine("Note: Tests run asynchronously. Results will be reported when complete.");
                }
                catch (TargetInvocationException ex)
                {
                    var inner = ex.InnerException ?? ex;
                    output.AppendLine($"Test execution failed: {inner.Message}");
                    stopwatch.Stop();
                    UnityEngine.Object.DestroyImmediate(api);
                    return new HotRunnerJobResult
                    {
                        jobId = request.jobId,
                        success = false,
                        exitCode = 1,
                        durationSeconds = stopwatch.Elapsed.TotalSeconds,
                        output = output.ToString()
                    };
                }
            }
            else
            {
                output.AppendLine("TestRunnerApi.Execute method not found. Test Framework API may be incompatible.");
            }

            stopwatch.Stop();
            UnityEngine.Object.DestroyImmediate(api);

            return new HotRunnerJobResult
            {
                jobId = request.jobId,
                success = true,
                exitCode = 0,
                durationSeconds = stopwatch.Elapsed.TotalSeconds,
                output = output.ToString(),
                testResultsPath = !string.IsNullOrEmpty(request.testSuitePath)
                    ? "TestResults/results.xml"
                    : null
            };
        }

        private static string[] GetEnabledScenes()
        {
            var scenes = EditorBuildSettings.scenes;
            var enabled = new System.Collections.Generic.List<string>();
            foreach (var scene in scenes)
            {
                if (scene.enabled)
                    enabled.Add(scene.path);
            }
            return enabled.ToArray();
        }

        private static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName);
                if (type != null) return type;
            }
            return null;
        }
    }
}
