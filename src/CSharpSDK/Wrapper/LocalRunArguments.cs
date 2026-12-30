 extern alias LBTRestSharp; using System;
using LBT.Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PollinationSDK.Wrapper
{
    public class LocalRunArguments
    {

        private List<AnyOf<JobArgument, JobPathArgument>> _args { get; }

        public LocalRunArguments(List<AnyOf<JobArgument, JobPathArgument>> arguments)
        {
            // check if there are any cloud path artifacts
            var invalidCloudAssets = arguments.OfType<JobPathArgument>().Where(_ => _.IsAssetUploaded()).Select(_ => $"{_.ToUserFriendlyString(true)}").Distinct();
            if (invalidCloudAssets.Any())
            {
                var error = $"Cannot run a local study with cloud assets:\n\n{string.Join(Environment.NewLine, invalidCloudAssets)}";
                throw new ArgumentException(error);
            }

            this._args = arguments;
        }

        //public void Validate(RecipeInterface recipe)
        //{
        //    // check if any required parameters are missing
        //    var resuired = recipe.InputList.Where(_ => _.Required).Select(_ => _.Name);

        //    var missingRequired = resuired.Where(_ => !this._dic.ContainsKey(_));
        //    if (missingRequired.Any())
        //    {
        //        var msg = string.Join(",", missingRequired);
        //        throw new ArgumentException($"Missing required parameters [{msg}]!");
        //    }
        //}

        private List<AnyOf<JobArgument, JobPathArgument>> CopyLocalPathArgs(string folder, string relativeSubfolder = null)
        {
            var destRoot = string.IsNullOrEmpty(relativeSubfolder)
                ? folder
                : Path.Combine(folder, relativeSubfolder);
            Directory.CreateDirectory(destRoot);

            var newArgs = new List<AnyOf<JobArgument, JobPathArgument>>();
            foreach (var item in this._args)
            {
                if (item.Obj is JobPathArgument p)
                {
                    //copy to folder
                    var tempPath = (p.Source.Obj as PollinationSDK.ProjectFolder).Path;
                    var pathName = string.Empty;
                    if (!Helper.IsDirectory(tempPath)) // file type
                    {
                        if (!File.Exists(tempPath))
                            throw new ArgumentException($"Failed to find path argument {tempPath}");
                        var fileName = Path.GetFileName(tempPath);
                        var newPath = Path.Combine(destRoot, fileName);
                        File.Copy(tempPath, newPath, true);
                        if (!File.Exists(newPath))
                            throw new ArgumentException($"Failed to find path argument {newPath}");

                        pathName = string.IsNullOrEmpty(relativeSubfolder)
                            ? fileName
                            : Path.Combine(relativeSubfolder, fileName).Replace("\\", "/");
                    }
                    else // folder type
                    {
                        if (!Directory.Exists(tempPath))
                            throw new ArgumentException($"Failed to find path argument {tempPath}");

                        // copy all contents from tempPath to targetDir
                        var targetDir = string.IsNullOrEmpty(relativeSubfolder)
                            ? destRoot
                            : Path.Combine(destRoot, p.Name);
                        Directory.CreateDirectory(targetDir);
                        var subDirs = Directory.GetDirectories(tempPath, "*", SearchOption.AllDirectories);
                        foreach (var dir in subDirs)
                        {
                            Directory.CreateDirectory(dir.Replace(tempPath, targetDir));
                        }

                        var subfiles = Directory.GetFiles(tempPath, "*.*", SearchOption.AllDirectories);
                        foreach (var f in subfiles)
                        {
                            var targetPath = f.Replace(tempPath, targetDir);
                            File.Copy(f, targetPath, true);
                        }

                        pathName = string.IsNullOrEmpty(relativeSubfolder)
                            ? folder
                            : Path.Combine(relativeSubfolder, p.Name).Replace("\\", "/");
                    }

                    newArgs.Add(new JobPathArgument(p.Name, new ProjectFolder(path: pathName)));

                }
                else if (item.Obj is JobArgument arg)
                {
                    newArgs.Add(arg.DuplicateJobArgument());
                }
            }
            return newArgs;
        }

        private Dictionary<string, object> BuildInputDictionary(string folder, string relativeSubfolder = null)
        {
            var dic = new Dictionary<string, object>();
            var args = CopyLocalPathArgs(folder, relativeSubfolder);
            foreach (var item in args)
            {
                var argName = string.Empty;
                object argValue = string.Empty;

                if (item.Obj is JobPathArgument p)
                {
                    argName = p.Name;
                    argValue = (p.Source.Obj as PollinationSDK.ProjectFolder).Path;
                }
                else if (item.Obj is JobArgument arg)
                {
                    argName = arg.Name;
                    argValue = arg.Value;
                }

                dic.Add(argName, argValue);
            }

            return dic;
        }

        public string SaveToFolder(string folder)
        {
            var dic = BuildInputDictionary(folder);

            string json = JsonConvert.SerializeObject(dic, Formatting.Indented);
            var path = Path.Combine(folder, "inputs.json");
            File.WriteAllText(path, json);
            if (!File.Exists(path))
                throw new ArgumentException("Failed to save inputs.json");
            return path;
        }

        public static string SaveMultiRunToFolder(List<List<AnyOf<JobArgument, JobPathArgument>>> allRunArgs, string folder)
        {
            if (allRunArgs == null || !allRunArgs.Any())
                throw new ArgumentException("No run arguments provided.");

            if (allRunArgs.Count == 1)
                return new LocalRunArguments(allRunArgs[0]).SaveToFolder(folder);

            var runs = new List<Dictionary<string, object>>();
            for (int i = 0; i < allRunArgs.Count; i++)
            {
                var runId = $"run_{i:D2}";
                var relSubdir = Path.Combine("_inputs", runId);
                var localArg = new LocalRunArguments(allRunArgs[i]);
                var dic = localArg.BuildInputDictionary(folder, relSubdir);
                if (!dic.ContainsKey("simulation_id") || dic["simulation_id"] == null || string.IsNullOrWhiteSpace(dic["simulation_id"].ToString()))
                {
                    dic["simulation_id"] = runId;
                }
                runs.Add(dic);
            }

            string json = JsonConvert.SerializeObject(runs, Formatting.Indented);
            var path = Path.Combine(folder, "inputs.json");
            File.WriteAllText(path, json);
            if (!File.Exists(path))
                throw new ArgumentException("Failed to save inputs.json");
            return path;
        }

        public static string ToJson(object obj)
        {
            return JsonConvert.SerializeObject(obj, JsonSetting.AnyOfConvertSetting);
        }

        public static object FromJson(string json)
        {
            var obj = JsonConvert.DeserializeObject<List<AnyOf<JobArgument, JobPathArgument>>>(json, JsonSetting.AnyOfConvertSetting);
            return obj;
        }

    }

}
