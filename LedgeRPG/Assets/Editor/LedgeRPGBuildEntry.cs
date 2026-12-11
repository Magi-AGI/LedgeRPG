using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Magi.LedgeRPG.EditorTools
{
    /// Batch-mode standalone build entry point for Track B (see
    /// docs/track-b-brick-chunk-milestone.md). Editor-only: it lives in Assets/Editor,
    /// outside the Magi.LedgeRPG asmdef folder, so Unity compiles it into the
    /// predefined Assembly-CSharp-Editor and it never ships in a player.
    ///
    /// Usage (no interactive window; the Editor exits when the method returns):
    ///   Unity.exe -batchmode -nographics -quit
    ///     -projectPath <repo>/LedgeRPG -buildTarget Win64
    ///     -executeMethod Magi.LedgeRPG.EditorTools.LedgeRPGBuildEntry.BuildStandaloneWindows64
    ///     [-ledgerpgBuildOutput <path to .exe>] -logFile <log path>
    ///
    /// Scenes come from EditorBuildSettings (its enabled entries; this script doesn't
    /// change them). Scene 0 must be Assets/Scenes/LedgeRPGMain.unity, or the build is
    /// refused. Default output: <project>/Build/StandaloneWindows64/LedgeRPG.exe
    /// (gitignored by **/[Bb]uild/). Exit code: 0 on BuildResult.Succeeded,
    /// otherwise nonzero via EditorApplication.Exit.
    ///
    /// Round 4: before building, it makes sure the scene's shared URP material
    /// exists under a Resources folder (see EnsurePaperMaterial).
    ///
    /// Round 5: BuildBrickChunkDemo builds the flat brick-chunk demo
    /// (Assets/Scenes/BrickChunkDemo.unity, created on first use) from an explicit
    /// one-scene list into its own folder, Build/BrickChunkDemo/. It leaves
    /// EditorBuildSettings and the round-4 food game in Build/StandaloneWindows64/
    /// alone.
    ///   Unity.exe -batchmode -nographics -quit -projectPath ... -buildTarget Win64
    ///     -executeMethod Magi.LedgeRPG.EditorTools.LedgeRPGBuildEntry.BuildBrickChunkDemo
    ///     [-ledgerpgBuildOutput <path to .exe>] -logFile <log path>
    public static class LedgeRPGBuildEntry
    {
        public const string MainScenePath = "Assets/Scenes/LedgeRPGMain.unity";
        public const string DefaultRelativeOutput = "Build/StandaloneWindows64/LedgeRPG.exe";
        public const string BrickChunkScenePath = "Assets/Scenes/BrickChunkDemo.unity";
        public const string BrickChunkRelativeOutput = "Build/BrickChunkDemo/LedgeRPGBrickChunks.exe";
        private const string BrickChunkBootstrapType = "Magi.LedgeRPG.BrickChunkBootstrap, Magi.LedgeRPG";
        public const string PaperMaterialFolder = "Assets/_Project/Resources/LedgeRPG";
        public const string PaperMaterialPath = PaperMaterialFolder + "/PaperLit.mat";
        private const string UrpLitShader = "Universal Render Pipeline/Lit";
        private const string OutputArg = "-ledgerpgBuildOutput";
        private const string LogPrefix = "[LedgeRPGBuildEntry] ";

        public static void BuildStandaloneWindows64()
        {
            int exitCode;
            try
            {
                exitCode = Build();
            }
            catch (Exception e)
            {
                Debug.LogError(LogPrefix + "EXCEPTION " + e);
                exitCode = 3;
            }

            Debug.Log(LogPrefix + "exit code " + exitCode);
            // On success return normally and let -quit exit with 0. Any failure
            // exits explicitly so the batch caller sees a nonzero code.
            if (exitCode != 0)
                EditorApplication.Exit(exitCode);
        }

        private static int Build()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string output = ArgValue(OutputArg) ?? Path.Combine(projectRoot, DefaultRelativeOutput);
            output = Path.GetFullPath(output);

            string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            Debug.Log(LogPrefix + $"batchmode={Application.isBatchMode} unity={Application.unityVersion} " +
                      $"activeTarget={EditorUserBuildSettings.activeBuildTarget} output={output} " +
                      $"scenes=[{string.Join(", ", scenes)}]");

            if (scenes.Length == 0 || scenes[0] != MainScenePath)
            {
                Debug.LogError(LogPrefix + $"refusing to build: scene 0 must be {MainScenePath}");
                return 2;
            }

            EnsurePaperMaterial();

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary s = report.summary;
            Debug.Log(LogPrefix + $"RESULT {s.result} platform={s.platform} output={s.outputPath} " +
                      $"sizeBytes={s.totalSize} seconds={s.totalTime.TotalSeconds:F1} " +
                      $"errors={s.totalErrors} warnings={s.totalWarnings}");
            return s.result == BuildResult.Succeeded ? 0 : 1;
        }

        /// The pink fix needs this. The paper-rules scene paints every runtime
        /// primitive with one URP material that PaperMaterials loads with
        /// Resources.Load. Keeping that material in a Resources folder is what puts
        /// "Universal Render Pipeline/Lit" (and the variants the material uses) into
        /// every player. Shader.Find on its own would only find the shader if
        /// something else happened to include it. Creates the asset if it is missing;
        /// throws, which fails the build, if it can't, or if an existing asset uses
        /// another shader.
        private static void EnsurePaperMaterial()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(PaperMaterialPath);
            if (existing != null)
            {
                Debug.Log(LogPrefix + $"paper material present: {PaperMaterialPath} shader={existing.shader.name}");
                if (existing.shader.name != UrpLitShader)
                    throw new InvalidOperationException(
                        $"{PaperMaterialPath} uses '{existing.shader.name}', expected '{UrpLitShader}'");
                return;
            }

            var shader = Shader.Find(UrpLitShader);
            if (shader == null)
                throw new InvalidOperationException($"shader '{UrpLitShader}' not found; cannot create {PaperMaterialPath}");

            EnsureFolder("Assets/_Project/Resources");
            EnsureFolder(PaperMaterialFolder);

            var material = new Material(shader) { name = "PaperLit" };
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Smoothness", 0.2f);
            AssetDatabase.CreateAsset(material, PaperMaterialPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(PaperMaterialPath, ImportAssetOptions.ForceUpdate);

            var created = AssetDatabase.LoadAssetAtPath<Material>(PaperMaterialPath);
            if (created == null || created.shader.name != UrpLitShader)
                throw new InvalidOperationException($"created {PaperMaterialPath} but could not load it back with '{UrpLitShader}'");
            Debug.Log(LogPrefix + $"created {PaperMaterialPath} shader={created.shader.name}");
        }

        public static void BuildBrickChunkDemo()
        {
            int exitCode;
            try
            {
                exitCode = BuildBrickChunks();
            }
            catch (Exception e)
            {
                Debug.LogError(LogPrefix + "EXCEPTION " + e);
                exitCode = 3;
            }

            Debug.Log(LogPrefix + "exit code " + exitCode);
            if (exitCode != 0)
                EditorApplication.Exit(exitCode);
        }

        private static int BuildBrickChunks()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string output = Path.GetFullPath(ArgValue(OutputArg) ?? Path.Combine(projectRoot, BrickChunkRelativeOutput));

            EnsurePaperMaterial();
            EnsureBrickChunkScene();

            Debug.Log(LogPrefix + $"brick-chunk demo: batchmode={Application.isBatchMode} unity={Application.unityVersion} " +
                      $"scenes=[{BrickChunkScenePath}] output={output} (EditorBuildSettings not used)");

            var options = new BuildPlayerOptions
            {
                scenes = new[] { BrickChunkScenePath },
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary s = report.summary;
            Debug.Log(LogPrefix + $"RESULT {s.result} platform={s.platform} output={s.outputPath} " +
                      $"sizeBytes={s.totalSize} seconds={s.totalTime.TotalSeconds:F1} " +
                      $"errors={s.totalErrors} warnings={s.totalWarnings}");
            return s.result == BuildResult.Succeeded ? 0 : 1;
        }

        /// Creates Assets/Scenes/BrickChunkDemo.unity the first time: Unity's default camera and
        /// directional light, plus one GameObject carrying BrickChunkBootstrap, which builds
        /// everything else at runtime. An existing scene is left as it is.
        private static void EnsureBrickChunkScene()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(BrickChunkScenePath) != null)
            {
                Debug.Log(LogPrefix + $"brick-chunk scene present: {BrickChunkScenePath}");
                return;
            }

            var bootstrapType = Type.GetType(BrickChunkBootstrapType);
            if (bootstrapType == null)
                throw new InvalidOperationException($"type '{BrickChunkBootstrapType}' not found; cannot create {BrickChunkScenePath}");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var demo = new GameObject("BrickChunkDemo");
            demo.AddComponent(bootstrapType);
            if (!EditorSceneManager.SaveScene(scene, BrickChunkScenePath))
                throw new InvalidOperationException($"could not save {BrickChunkScenePath}");
            AssetDatabase.Refresh();
            Debug.Log(LogPrefix + $"created {BrickChunkScenePath} with default camera + light and a {bootstrapType.Name}");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            string leaf = Path.GetFileName(path);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        private static string ArgValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
