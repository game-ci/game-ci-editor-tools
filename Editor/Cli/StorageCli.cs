using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameCI.EditorTools.Utilities;
using UnityEngine;

namespace GameCI.EditorTools.Cli
{
    public class StorageCli
    {
        public static async Task<bool> CheckAwsInstalled()
        {
            var commmandString = "aws --version";
            var result = await EditorSystem.RunProcessAsync(commmandString);
            return result.Item1 == 0;
        }

        public static async void RunAwsCommand(string args)
        {
            var commmandStart = "aws ";
            var result = await EditorSystem.RunProcessAsync(commmandStart+args);
        }

        public static async Task<string[]> GetFiles()
        {
            var storageString = "aws s3 ls s3://game-ci-test-storage/ci-large-storage/";
            var res = (await EditorSystem.RunProcessAsync(storageString)).Item2
                .Replace("PRE", "")
                .Replace(" ", "")
                .Replace("/", "")
                .Split("\n");
            return res.Take(res.Length - 2).ToArray();
        }

        // public static async Task SyncFilesDown()
        // {
        //     var path = Path.Join(Application.dataPath, "/../Packages", LargeContentEditorWindow.LargeContentFolderName);
        //     var storageString = $"aws s3 sync s3://game-ci-test-storage/ci-large-storage/ {path}";
        //     var result = await EditorSystem.RunProcessAsync(storageString);
        //     Debug.Log(result.Item1);
        //     Debug.Log(result.Item2);
        // }
        //
        // public static async Task SyncFilesUp()
        // {
        //     var path = Path.Join(Application.dataPath, "/../Packages", LargeContentEditorWindow.LargeContentFolderName);
        //     var storageString = $"aws s3 sync {path} s3://game-ci-test-storage/ci-large-storage/ --delete";
        //     var result = await EditorSystem.RunProcessAsync(storageString);
        //     Debug.Log(result.Item1);
        //     Debug.Log(result.Item2);
        // }

        public static async void Copy(string from, string to)
        {
            var storageString = $"aws s3 cp {from} {to}";
            await EditorSystem.RunProcessAsync(storageString);
        }
    }
}
