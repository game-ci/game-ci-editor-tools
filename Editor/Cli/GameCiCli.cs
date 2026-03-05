using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameCI.EditorTools.Settings;
using GameCI.EditorTools.Utilities;
using UnityEngine;

namespace GameCI.EditorTools.Cli
{
    public class GameCiCli
    {
        public static async Task<bool> CheckGameCiInstalled()
        {
            var commmandString = $"yarn --cwd ./../unity-builder/ run --version";
            var result = await EditorSystem.RunProcessAsync(commmandString);
            return result.Item1 == 0;
        }

        public static async Task<string> ListGameCi()
        {
            var commmandString = $"yarn --cwd ./../unity-builder/ run cli -m list-resources";
            var result = await EditorSystem.RunProcessAsync(commmandString);
            return result.Item2;
        }

        public static async Task<string> DescribeGameCiBuild(string selectedBuild)
        {
            var commmandString = $"yarn --cwd ./../unity-builder/ run cli -m describe-resource --select {selectedBuild}";
            var result = await EditorSystem.RunProcessAsync(commmandString);
            return result.Item2;
        }

        public static async Task<string> ListGameCiJobs()
        {
            var commmandString = $"yarn --cwd ./../unity-builder/ run cli -m list-resources";
            var result = await EditorSystem.RunProcessAsync(commmandString);
            var results = result.Item2
              .Split("\n")
              .Where(x=>x.StartsWith("Task Stack"));
          if(results.Any()){
            return results
                .Aggregate((x, y)=>x+"\n"+y);
          }else{
            return string.Empty;
          }

        }

        public static async Task<string> RunCommand(string command, bool logResult = false)
        {
            var commmandString = $"yarn --cwd ./../unity-builder/ run cli -m {command}";
            var result = await EditorSystem.RunProcessAsync(commmandString);
            if(logResult) Debug.Log(result.Item2);
            return result.Item2;
        }

        public static async Task<string> RunHelp()
        {
            var commmandString = $"yarn --cwd ./../unity-builder/ run cli --help";
            var result = await EditorSystem.RunProcessAsync(commmandString);
            return result.Item2;
        }

        public static string GetRelativePathToProject()
        {
            return "--projectPath " + Path.GetRelativePath("./../unity-builder/", Path.Combine(Application.dataPath, ".."));
        }

        public static string GetInputOverrides()
        {
            return GameCISettingsData.GetOrCreateSettings().OverrideEnabled
                ? "--populateOverride true --readInputFromOverrideList " + GameCISettingsData.GetOrCreateSettings().Overrides.Select(x => x.Key).Aggregate((x, y) => x + "," + y)
                : "";
        }

        public static async Task<string> WatchGameCiBuild(string selectedBuild)
        {
            var commmandString = $"yarn --cwd ./../unity-builder/ run cli -m watch {selectedBuild}";
            var result = await EditorSystem.RunProcessAsync(commmandString);
            return result.Item2;
        }

        public static async Task<string> StopGameCiBuild(string selectedBuild)
        {
            var commmandString = $"yarn --cwd ./../unity-builder/ run cli -m stop {selectedBuild}";
            var result = await EditorSystem.RunProcessAsync(commmandString);
            return result.Item2;
        }
    }
}
