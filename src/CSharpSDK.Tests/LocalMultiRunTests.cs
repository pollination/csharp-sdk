using LBT.Newtonsoft.Json;
using NUnit.Framework;
using PollinationSDK.Wrapper;
using System;
using System.Collections.Generic;
using System.IO;

namespace PollinationSDK.LocalTests
{
    [TestFixture]
    public class LocalMultiRunTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "PollinationSDK_LocalMultiRunTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }

        [Test]
        public void SaveMultiRunToFolder_IsolatesSameNamedFiles()
        {
            var srcA = Path.Combine(_tempDir, "srcA");
            var srcB = Path.Combine(_tempDir, "srcB");
            Directory.CreateDirectory(srcA);
            Directory.CreateDirectory(srcB);

            var fileA = Path.Combine(srcA, "model.hbjson");
            var fileB = Path.Combine(srcB, "model.hbjson");
            File.WriteAllText(fileA, "model-A-content");
            File.WriteAllText(fileB, "model-B-content");

            var workDir = Path.Combine(_tempDir, "work");
            Directory.CreateDirectory(workDir);

            var allRuns = new List<List<AnyOf<JobArgument, JobPathArgument>>>
            {
                new List<AnyOf<JobArgument, JobPathArgument>>
                {
                    new JobPathArgument("model", new ProjectFolder(path: fileA)),
                    new JobArgument("cpu-count", 2),
                },
                new List<AnyOf<JobArgument, JobPathArgument>>
                {
                    new JobPathArgument("model", new ProjectFolder(path: fileB)),
                    new JobArgument("cpu-count", 4),
                },
            };

            var inputsPath = LocalRunArguments.SaveMultiRunToFolder(allRuns, workDir);
            Assert.IsTrue(File.Exists(inputsPath));

            var parsed = JsonConvert.DeserializeObject<List<Dictionary<string, object>>>(File.ReadAllText(inputsPath));
            Assert.AreEqual(2, parsed.Count);
            Assert.AreEqual("run_00", parsed[0]["simulation_id"].ToString());
            Assert.AreEqual("run_01", parsed[1]["simulation_id"].ToString());
            Assert.AreEqual("_inputs/run_00/model.hbjson", parsed[0]["model"].ToString());
            Assert.AreEqual("_inputs/run_01/model.hbjson", parsed[1]["model"].ToString());

            Assert.AreEqual("model-A-content", File.ReadAllText(Path.Combine(workDir, "_inputs", "run_00", "model.hbjson")));
            Assert.AreEqual("model-B-content", File.ReadAllText(Path.Combine(workDir, "_inputs", "run_01", "model.hbjson")));
        }

        [Test]
        public void CheckLocalJobStatus_And_GetLocalRunFolders_MultiRun()
        {
            var jobDir = Path.Combine(_tempDir, "study", "my_job");
            var jobLogs = Path.Combine(jobDir, "__logs__");
            var run0Dir = Path.Combine(jobDir, "run_00");
            var run1Dir = Path.Combine(jobDir, "run_01");
            Directory.CreateDirectory(jobLogs);
            Directory.CreateDirectory(Path.Combine(run0Dir, "__logs__"));
            Directory.CreateDirectory(Path.Combine(run1Dir, "__logs__"));

            File.WriteAllText(
                Path.Combine(jobLogs, "status.json"),
                "{\"id\":\"job-1\",\"status\":{\"type\":\"JobStatus\",\"status\":\"Completed\",\"runs_completed\":1,\"runs_failed\":1,\"runs_cancelled\":0}}"
            );
            File.WriteAllText(
                Path.Combine(run0Dir, "__logs__", "status.json"),
                "{\"id\":\"job-1_00\",\"status\":{\"type\":\"RunStatus\",\"status\":\"Succeeded\"}}"
            );
            File.WriteAllText(
                Path.Combine(run1Dir, "__logs__", "status.json"),
                "{\"id\":\"job-1_01\",\"status\":{\"type\":\"RunStatus\",\"status\":\"Failed\"}}"
            );
            File.WriteAllText(
                Path.Combine(run1Dir, "__logs__", "err.log"),
                "2026-12-30 00:00:00 ERROR [run_01]: EnergyPlus failed"
            );

            // Partial failure job with >=1 succeeded run reports Succeeded so user can inspect completed runs
            Assert.AreEqual(RunStatusEnum.Succeeded, JobRunner.CheckLocalJobStatus(Path.Combine(_tempDir, "study")));
            Assert.AreEqual(RunStatusEnum.Succeeded, JobRunner.CheckLocalJobStatus(run0Dir));
            Assert.AreEqual(RunStatusEnum.Failed, JobRunner.CheckLocalJobStatus(run1Dir));

            var runFolders = JobRunner.GetLocalRunFolders(Path.Combine(_tempDir, "study"));
            Assert.AreEqual(2, runFolders.Count);
            Assert.AreEqual(run0Dir, runFolders[0]);
            Assert.AreEqual(run1Dir, runFolders[1]);

            Assert.AreEqual("2026-12-30 00:00:00 ERROR [run_01]: EnergyPlus failed", JobRunner.GetJobErrors(run1Dir));
        }

        [Test]
        public void CheckLocalJobStatus_SingleRunBackwardCompatible()
        {
            var runDir = Path.Combine(_tempDir, "single", "Unnamed");
            Directory.CreateDirectory(Path.Combine(runDir, "__logs__"));
            File.WriteAllText(
                Path.Combine(runDir, "__logs__", "status.json"),
                "{\"id\":\"single-1\",\"status\":{\"type\":\"RunStatus\",\"status\":\"Succeeded\"}}"
            );

            Assert.AreEqual(RunStatusEnum.Succeeded, JobRunner.CheckLocalJobStatus(Path.Combine(_tempDir, "single")));
            Assert.IsEmpty(JobRunner.GetLocalRunFolders(Path.Combine(_tempDir, "single")));
        }

        [Test]
        public void ScheduledJobInfo_SurfacesLocalJobErrorMessage_WhenErrLogMissing()
        {
            var emptyDir = Path.Combine(_tempDir, "failed_before_luigi");
            Directory.CreateDirectory(emptyDir);

            var jobJson = "{\"JobID\":\"test-id\",\"SavedLocalPath\":\"" + emptyDir.Replace("\\", "\\\\") + "\",\"LocalJob\":{\"IsLocalJob\":true,\"LocalJobStatus\":\"Failed\",\"LocalJobErrorMessage\":\"Please log in to Pollination first.\"}}";
            var schJob = ScheduledJobInfo.FromJson(jobJson);

            Assert.AreEqual("Please log in to Pollination first.", schJob.LocalJob.LocalJobErrorMessage);
            var ex = Assert.Throws<ArgumentException>(() => schJob.GetRunInfo(0));
            Assert.AreEqual("Please log in to Pollination first.", ex.Message);
        }

        [Test]
        public void RunInfo_FromMultiRunSubfolder_ResolvesParentJobJsonAndIsolatesRun()
        {
            var workRoot = Path.Combine(_tempDir, "Unnamed");
            var jobDir = Path.Combine(workRoot, "Unnamed");
            var jobLogs = Path.Combine(jobDir, "__logs__");
            var run0Dir = Path.Combine(jobDir, "run_00");
            var run1Dir = Path.Combine(jobDir, "run_01");
            Directory.CreateDirectory(jobLogs);
            Directory.CreateDirectory(Path.Combine(run0Dir, "__logs__"));
            Directory.CreateDirectory(Path.Combine(run1Dir, "__logs__"));

            File.WriteAllText(
                Path.Combine(workRoot, "job.json"),
                "{\"JobID\":\"job-multi\",\"SavedLocalPath\":\"" + workRoot.Replace("\\", "\\\\") + "\",\"LocalJob\":{\"IsLocalJob\":true,\"ProjectSlug\":\"pollination/demo\",\"LocalJobStatus\":\"Succeeded\"}}"
            );
            File.WriteAllText(
                Path.Combine(jobLogs, "status.json"),
                "{\"id\":\"job-multi\",\"status\":{\"type\":\"JobStatus\",\"status\":\"Completed\",\"runs_completed\":2,\"runs_failed\":0,\"runs_cancelled\":0}}"
            );
            File.WriteAllText(
                Path.Combine(run0Dir, "__logs__", "status.json"),
                "{\"id\":\"job-multi_00\",\"status\":{\"type\":\"RunStatus\",\"status\":\"Succeeded\"}}"
            );
            File.WriteAllText(
                Path.Combine(run1Dir, "__logs__", "status.json"),
                "{\"id\":\"job-multi_01\",\"status\":{\"type\":\"RunStatus\",\"status\":\"Succeeded\"}}"
            );

            // Reconstructing RunInfo from a multi-run subfolder (as LoadAssets does via LOCAL:<run0Dir>)
            var run0Info = new RunInfo(run0Dir);
            Assert.IsTrue(run0Info.IsLocalRun);
            Assert.AreEqual(Path.GetFullPath(run0Dir), run0Info.RunID);
            Assert.AreEqual("pollination/demo", run0Info.ProjectSlug);
            Assert.AreEqual("Status: Succeeded", run0Info.GetStatusMessage());

            // Single-run style folder (job.json directly in root) still works unchanged
            var rootInfo = new RunInfo(workRoot);
            Assert.AreEqual(workRoot, rootInfo.RunID);
        }

        [Test]
        public void RunInfo_MultiRun_GetLocalInputs_SkipsInternalKeys_And_LoadLocalRunAssets_IsolatesOutputs()
        {
            var workRoot = Path.Combine(_tempDir, "Study");
            var jobDir = Path.Combine(workRoot, "Study");
            var jobLogs = Path.Combine(jobDir, "__logs__");
            var run0Dir = Path.Combine(jobDir, "run_00");
            var run1Dir = Path.Combine(jobDir, "run_01");
            Directory.CreateDirectory(jobLogs);
            Directory.CreateDirectory(Path.Combine(run0Dir, "__logs__"));
            Directory.CreateDirectory(Path.Combine(run1Dir, "__logs__"));
            Directory.CreateDirectory(Path.Combine(workRoot, "_inputs", "run_00"));
            Directory.CreateDirectory(Path.Combine(workRoot, "_inputs", "run_01"));

            File.WriteAllText(Path.Combine(workRoot, "_inputs", "run_00", "model.hbjson"), "model-0");
            File.WriteAllText(Path.Combine(workRoot, "_inputs", "run_01", "model.hbjson"), "model-1");
            File.WriteAllText(Path.Combine(run0Dir, "eui.json"), "{\"eui\": 100}");
            File.WriteAllText(Path.Combine(run1Dir, "eui.json"), "{\"eui\": 200}");

            File.WriteAllText(
                Path.Combine(workRoot, "inputs.json"),
                "[{\"model\":\"_inputs/run_00/model.hbjson\",\"simulation_id\":\"run_00\",\"__run_id__\":\"run_00\"},{\"model\":\"_inputs/run_01/model.hbjson\",\"simulation_id\":\"run_01\",\"__run_id__\":\"run_01\"}]"
            );
            File.WriteAllText(
                Path.Combine(jobLogs, "status.json"),
                "{\"id\":\"job-m2\",\"status\":{\"type\":\"JobStatus\",\"status\":\"Completed\",\"runs_completed\":2,\"runs_failed\":0,\"runs_cancelled\":0}}"
            );
            File.WriteAllText(
                Path.Combine(run0Dir, "__logs__", "status.json"),
                "{\"id\":\"job-m2_00\",\"status\":{\"type\":\"RunStatus\",\"status\":\"Succeeded\"}}"
            );
            File.WriteAllText(
                Path.Combine(run1Dir, "__logs__", "status.json"),
                "{\"id\":\"job-m2_01\",\"status\":{\"type\":\"RunStatus\",\"status\":\"Succeeded\"}}"
            );

            var recipe = new RecipeInterface(
                metadata: new MetaData("annual-energy-use", "0.5.11"),
                source: "https://api.pollination.solutions/registries/ladybug-tools/recipe/annual-energy-use/0.5.11",
                inputs: new List<AnyOf<DAGGenericInput, DAGStringInput, DAGIntegerInput, DAGNumberInput, DAGBooleanInput, DAGFolderInput, DAGFileInput, DAGPathInput, DAGArrayInput, DAGJSONObjectInput>>
                {
                    new DAGFileInput("model", required: true)
                },
                outputs: new List<AnyOf<DAGGenericOutput, DAGStringOutput, DAGIntegerOutput, DAGNumberOutput, DAGBooleanOutput, DAGFolderOutput, DAGFileOutput, DAGPathOutput, DAGArrayOutput, DAGJSONObjectOutput>>
                {
                    new DAGFileOutput("eui", from: new FileReference("eui.json"))
                }
            );
            var jobInfo = new JobInfo(recipe);
            jobInfo.SetLocalJob("pollination", "demo", _tempDir, 2);
            jobInfo.LocalJobStatus = RunStatusEnum.Succeeded.ToString();
            var schJob = new ScheduledJobInfo(jobInfo, workRoot);
            File.WriteAllText(Path.Combine(workRoot, "job.json"), schJob.ToJson());

            // Verify GetInputs skips simulation_id / __run_id__
            var r0 = schJob.GetRunInfo(0);
            var r1 = schJob.GetRunInfo(1);
            var r0Inputs = r0.GetInputs();
            Assert.AreEqual(1, r0Inputs.Count);
            Assert.AreEqual("model", r0Inputs[0].Name);

            // Verify LoadLocalRunAssets loads isolated output + falls back to _localJobRoot for input
            var r0Outputs = r0.GetOutputAssets("grasshopper");
            var r1Outputs = r1.GetOutputAssets("grasshopper");
            var loaded0 = r0.LoadLocalRunAssets(new List<RunAssetBase>(r0Outputs));
            var loaded1 = r1.LoadLocalRunAssets(new List<RunAssetBase>(r1Outputs));
            Assert.AreEqual("{\"eui\": 100}", File.ReadAllText(loaded0[0].LocalPath));
            Assert.AreEqual("{\"eui\": 200}", File.ReadAllText(loaded1[0].LocalPath));

            var loadedIn0 = r0.LoadLocalRunAssets(new List<RunAssetBase>(r0.GetInputAssets()));
            Assert.AreEqual("model-0", File.ReadAllText(loadedIn0[0].LocalPath));
        }

        [Test]
        public void SingleRun_EndToEnd_BackwardCompatibleWithLegacyLayoutAndStatus()
        {
            var srcDir = Path.Combine(_tempDir, "src_single");
            Directory.CreateDirectory(srcDir);
            var modelSrc = Path.Combine(srcDir, "model.hbjson");
            File.WriteAllText(modelSrc, "single-model-data");

            var workRoot = Path.Combine(_tempDir, "SingleStudy");
            var simDir = Path.Combine(workRoot, "SingleStudy");
            Directory.CreateDirectory(Path.Combine(simDir, "__logs__"));

            // Save single-run inputs using legacy SaveToFolder path
            var singleArgs = new List<AnyOf<JobArgument, JobPathArgument>>
            {
                new JobPathArgument("model", new ProjectFolder(path: modelSrc)),
                new JobArgument("cpu-count", 2),
            };
            var inputsPath = new LocalRunArguments(singleArgs).SaveToFolder(workRoot);
            Assert.IsTrue(File.Exists(inputsPath));
            Assert.IsTrue(File.ReadAllText(inputsPath).TrimStart().StartsWith("{"));

            // Legacy status.json (no "type" key on status object)
            File.WriteAllText(
                Path.Combine(simDir, "__logs__", "status.json"),
                "{\"id\":\"legacy-1\",\"status\":{\"status\":\"Succeeded\"}}"
            );
            File.WriteAllText(Path.Combine(simDir, "eui.json"), "{\"eui\": 42}");

            var recipe = new RecipeInterface(
                metadata: new MetaData("annual-energy-use", "0.5.11"),
                source: "https://api.pollination.solutions/registries/ladybug-tools/recipe/annual-energy-use/0.5.11",
                inputs: new List<AnyOf<DAGGenericInput, DAGStringInput, DAGIntegerInput, DAGNumberInput, DAGBooleanInput, DAGFolderInput, DAGFileInput, DAGPathInput, DAGArrayInput, DAGJSONObjectInput>>
                {
                    new DAGFileInput("model", required: true),
                    new DAGIntegerInput("cpu-count", _default: 1),
                },
                outputs: new List<AnyOf<DAGGenericOutput, DAGStringOutput, DAGIntegerOutput, DAGNumberOutput, DAGBooleanOutput, DAGFolderOutput, DAGFileOutput, DAGPathOutput, DAGArrayOutput, DAGJSONObjectOutput>>
                {
                    new DAGFileOutput("eui", from: new FileReference("eui.json"))
                }
            );
            var jobInfo = new JobInfo(recipe);
            jobInfo.SetLocalJob("pollination", "demo", _tempDir, 2);
            jobInfo.LocalJobStatus = JobRunner.CheckLocalJobStatus(workRoot).ToString();
            Assert.AreEqual(RunStatusEnum.Succeeded.ToString(), jobInfo.LocalJobStatus);
            Assert.IsEmpty(JobRunner.GetLocalRunFolders(workRoot));

            var schJob = new ScheduledJobInfo(jobInfo, workRoot);
            File.WriteAllText(Path.Combine(workRoot, "job.json"), schJob.ToJson());

            // Reload from disk like BrowseLocalJob / CheckStudyStatus
            var reloadedJob = ScheduledJobInfo.From(workRoot);
            var runInfo = reloadedJob.GetRunInfo(0);
            Assert.IsTrue(runInfo.IsLocalRun);
            Assert.AreEqual(workRoot, runInfo.RunID);
            Assert.AreEqual("Status: Succeeded", runInfo.GetStatusMessage());

            // Verify GetInputs, GetOutputAssets, AssetBase.GetRunInfo (both cached & uncached), and LoadLocalRunAssets
            var inputs = runInfo.GetInputs();
            Assert.AreEqual(2, inputs.Count);

            var outAssets = runInfo.GetOutputAssets("grasshopper");
            Assert.AreSame(runInfo, outAssets[0].GetRunInfo());

            // Simulate uncached RunOutputAsset reconstructed from LOCAL:<workRoot>
            var uncachedAsset = new RunOutputAsset(recipe.GetOutputs()[0], "grasshopper", $"LOCAL:{workRoot}");
            var rebuiltRunInfo = uncachedAsset.GetRunInfo();
            Assert.AreEqual(workRoot, rebuiltRunInfo.RunID);

            var saveAsDir = Path.Combine(_tempDir, "exported");
            var loadedOut = rebuiltRunInfo.LoadLocalRunAssets(new List<RunAssetBase>(outAssets), saveAsDir);
            Assert.AreEqual("{\"eui\": 42}", File.ReadAllText(loadedOut[0].LocalPath));
            Assert.AreEqual(Path.Combine(saveAsDir, "SingleStudy", "eui.json"), loadedOut[0].LocalPath);

            var loadedIn = rebuiltRunInfo.LoadLocalRunAssets(new List<RunAssetBase>(rebuiltRunInfo.GetInputAssets()));
            Assert.AreEqual("single-model-data", File.ReadAllText(loadedIn[0].LocalPath));
        }
    }
}
