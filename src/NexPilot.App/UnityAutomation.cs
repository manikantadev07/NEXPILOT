using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace NexPilot.App;

public sealed record UnityRunResult(
    bool Ok,
    string Message,
    string ProjectDir,
    bool LaunchedEditor,
    int ImportedModelsCount);

/// <summary>
/// Skydive-grade safe Unity 3D project & starter game generator (V14).
/// Creates real openable Unity projects under Documents\NexPilot\UnityProjects\ with:
/// - ProjectSettings/ProjectVersion.txt & Packages/manifest.json
/// - Assets/Scripts/ (PlayerController, CameraFollow, GameManager, Collectible)
/// - Assets/Editor/NexPilotSceneBuilder.cs (auto-builds & saves Assets/Scenes/Main.unity on first open)
/// - Assets/Models/ (auto-imports matching .glb/.fbx/.obj files from BlenderProjects or Downloads)
/// Launches installed Unity Editor directly onto the project (never downloads/installs silently).
/// </summary>
public static class UnityAutomation
{
    public static string ProjectsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "NexPilot",
        "UnityProjects");

    public static string? FindUnityEditorExecutable()
    {
        foreach (var pf in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     @"D:\Program Files",
                     @"E:\Program Files"
                 })
        {
            if (string.IsNullOrWhiteSpace(pf)) continue;
            var editorsDir = Path.Combine(pf, "Unity", "Hub", "Editor");
            if (!Directory.Exists(editorsDir)) continue;
            try
            {
                foreach (var dir in Directory.GetDirectories(editorsDir).OrderByDescending(d => d))
                {
                    var exe = Path.Combine(dir, "Editor", "Unity.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch { }
        }
        return null;
    }

    public static string? FindUnityHubExecutable()
    {
        foreach (var pf in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     @"D:\Program Files",
                     @"E:\Program Files"
                 })
        {
            if (string.IsNullOrWhiteSpace(pf)) continue;
            var hub = Path.Combine(pf, "Unity Hub", "Unity Hub.exe");
            if (File.Exists(hub)) return hub;
        }
        return null;
    }

    private static string DetectUnityVersion(string? editorExe)
    {
        if (string.IsNullOrWhiteSpace(editorExe)) return "2022.3.40f1";
        var match = Regex.Match(editorExe, @"\\Editor\\([^\\]+)\\Editor\\Unity\.exe", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : "2022.3.40f1";
    }

    public static UnityRunResult CreateAndLaunchProject(string prompt, string? customRootDir = null, bool launchIfInstalled = true)
    {
        var slug = BlenderAutomation.Slugify(prompt, "nexpilot-game");
        var root = customRootDir ?? ProjectsRoot;
        var projectDir = Path.Combine(root, $"{slug}-{DateTime.UtcNow:yyyyMMdd-HHmmss}");
        var pLower = (prompt ?? "").ToLowerInvariant();
        bool isRacing = pLower.Contains("car") || pLower.Contains("race") || pLower.Contains("racing") || pLower.Contains("కార్");
        bool isPlatformer = pLower.Contains("platform") || pLower.Contains("jump") || pLower.Contains("runner") || pLower.Contains("mario");

        var scriptsDir = Path.Combine(projectDir, "Assets", "Scripts");
        var editorDir = Path.Combine(projectDir, "Assets", "Editor");
        var scenesDir = Path.Combine(projectDir, "Assets", "Scenes");
        var modelsDir = Path.Combine(projectDir, "Assets", "Models");
        var settingsDir = Path.Combine(projectDir, "ProjectSettings");
        var packagesDir = Path.Combine(projectDir, "Packages");

        Directory.CreateDirectory(scriptsDir);
        Directory.CreateDirectory(editorDir);
        Directory.CreateDirectory(scenesDir);
        Directory.CreateDirectory(modelsDir);
        Directory.CreateDirectory(settingsDir);
        Directory.CreateDirectory(packagesDir);

        var editorExe = FindUnityEditorExecutable();
        var version = DetectUnityVersion(editorExe);

        File.WriteAllText(Path.Combine(settingsDir, "ProjectVersion.txt"),
            $"m_EditorVersion: {version}\n");

        File.WriteAllText(Path.Combine(packagesDir, "manifest.json"), """
            {
              "dependencies": {
                "com.unity.modules.animation": "1.0.0",
                "com.unity.modules.audio": "1.0.0",
                "com.unity.modules.physics": "1.0.0",
                "com.unity.modules.ui": "1.0.0",
                "com.unity.ugui": "1.0.0"
              }
            }
            """);

        // Auto-import latest matching model from BlenderProjects / Downloads if present
        int imported = 0;
        var matchingAsset = BlenderAutomation.FindLatestDownloaded3DAsset(isRacing ? "car" : null);
        if (matchingAsset is not null && !matchingAsset.EndsWith(".blend", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var dest = Path.Combine(modelsDir, Path.GetFileName(matchingAsset));
                if (!File.Exists(dest))
                {
                    File.Copy(matchingAsset, dest, overwrite: false);
                    imported++;
                }
            }
            catch { }
        }

        File.WriteAllText(Path.Combine(scriptsDir, "PlayerController.cs"), isRacing
            ? """
              using UnityEngine;

              [RequireComponent(typeof(Rigidbody))]
              public class PlayerController : MonoBehaviour
              {
                  public float acceleration = 28f;
                  public float maxSpeed = 24f;
                  public float turnSpeed = 95f;
                  private Rigidbody rb;

                  void Awake() { rb = GetComponent<Rigidbody>(); rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ; }

                  void FixedUpdate()
                  {
                      float throttle = Input.GetAxis("Vertical");
                      float steer = Input.GetAxis("Horizontal");
                      if (rb.velocity.magnitude < maxSpeed)
                          rb.AddForce(transform.forward * throttle * acceleration, ForceMode.Acceleration);
                      if (Mathf.Abs(throttle) > 0.05f)
                          transform.Rotate(0f, steer * turnSpeed * Mathf.Sign(throttle) * Time.fixedDeltaTime, 0f);
                  }
              }
              """
            : $$"""
              using UnityEngine;

              [RequireComponent(typeof(Rigidbody))]
              public class PlayerController : MonoBehaviour
              {
                  public float moveSpeed = {{(isPlatformer ? "8.5f" : "7.0f")}};
                  public float jumpForce = {{(isPlatformer ? "7.5f" : "6.0f")}};
                  private Rigidbody rb;
                  private bool grounded = true;

                  void Awake() { rb = GetComponent<Rigidbody>(); rb.freezeRotation = true; }

                  void Update()
                  {
                      if (Input.GetKeyDown(KeyCode.Space) && grounded)
                      {
                          rb.AddForce(Vector3.up * jumpForce, ForceMode.Impulse);
                          grounded = false;
                      }
                      if (Input.GetKeyDown(KeyCode.R))
                          transform.position = new Vector3(0f, 1.5f, 0f);
                  }

                  void FixedUpdate()
                  {
                      Vector3 move = new Vector3(Input.GetAxis("Horizontal"), 0f, Input.GetAxis("Vertical"));
                      if (move.sqrMagnitude > 1f) move.Normalize();
                      rb.MovePosition(rb.position + move * moveSpeed * Time.fixedDeltaTime);
                  }

                  void OnCollisionStay(Collision col) { grounded = true; }
              }
              """);

        File.WriteAllText(Path.Combine(scriptsDir, "CameraFollow.cs"), """
            using UnityEngine;

            public class CameraFollow : MonoBehaviour
            {
                public Transform target;
                public Vector3 offset = new Vector3(0f, 5.5f, -9f);
                public float smooth = 6f;

                void LateUpdate()
                {
                    if (target == null) return;
                    Vector3 desired = target.position + target.TransformDirection(offset);
                    transform.position = Vector3.Lerp(transform.position, desired, Time.deltaTime * smooth);
                    transform.LookAt(target.position + Vector3.up * 1.2f);
                }
            }
            """);

        File.WriteAllText(Path.Combine(scriptsDir, "Collectible.cs"), """
            using UnityEngine;

            public class Collectible : MonoBehaviour
            {
                void Update() { transform.Rotate(0f, 110f * Time.deltaTime, 0f, Space.World); }

                void OnTriggerEnter(Collider other)
                {
                    if (!other.CompareTag("Player")) return;
                    GameManager.Instance?.AddScore(10);
                    Destroy(gameObject);
                }
            }
            """);

        File.WriteAllText(Path.Combine(scriptsDir, "GameManager.cs"), """
            using UnityEngine;
            using UnityEngine.SceneManagement;

            public class GameManager : MonoBehaviour
            {
                public static GameManager Instance { get; private set; }
                public int Score { get; private set; }

                void Awake() { Instance = this; }
                public void AddScore(int pts) { Score += pts; }

                void OnGUI()
                {
                    GUI.skin.label.fontSize = 22;
                    GUI.Label(new Rect(18, 14, 300, 40), $"Score: {Score}  |  R: Reset");
                    if (GUI.Button(new Rect(18, 56, 110, 32), "Restart"))
                        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
                }
            }
            """);

        File.WriteAllText(Path.Combine(editorDir, "NexPilotSceneBuilder.cs"), """
            #if UNITY_EDITOR
            using UnityEditor;
            using UnityEditor.SceneManagement;
            using UnityEngine;

            [InitializeOnLoad]
            public static class NexPilotSceneBuilder
            {
                private const string ScenePath = "Assets/Scenes/Main.unity";
                static NexPilotSceneBuilder() { EditorApplication.delayCall += EnsureSceneOnce; }

                static void EnsureSceneOnce()
                {
                    if (System.IO.File.Exists(ScenePath)) return;
                    BuildStarterScene();
                }

                [MenuItem("NexPilot/Rebuild Starter Scene")]
                public static void BuildStarterScene()
                {
                    var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                    var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    ground.name = "Ground";
                    ground.transform.position = new Vector3(0f, -0.5f, 0f);
                    ground.transform.localScale = new Vector3(36f, 1f, 36f);

                    var player = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    player.name = "Player";
                    player.tag = "Player";
                    player.transform.position = new Vector3(0f, 1.5f, 0f);
                    player.AddComponent<Rigidbody>();
                    player.AddComponent<PlayerController>();

                    var gmObj = new GameObject("GameManager");
                    gmObj.AddComponent<GameManager>();

                    for (int i = 0; i < 6; i++)
                    {
                        var coin = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        coin.name = $"Coin_{i + 1}";
                        coin.transform.position = new Vector3((i - 2.5f) * 3.2f, 1.1f, 5f + (i % 2) * 3.5f);
                        coin.transform.localScale = new Vector3(0.8f, 0.12f, 0.8f);
                        coin.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                        coin.GetComponent<Collider>().isTrigger = true;
                        coin.AddComponent<Collectible>();
                    }

                    var cam = Camera.main;
                    if (cam != null)
                    {
                        var follow = cam.gameObject.AddComponent<CameraFollow>();
                        follow.target = player.transform;
                    }

                    EditorSceneManager.SaveScene(scene, ScenePath);
                    AssetDatabase.Refresh();
                }
            }
            #endif
            """);

        File.WriteAllText(Path.Combine(projectDir, "README_NEXPILOT.md"),
            $"# NexPilot Unity Project — {prompt}\n\n" +
            $"- Generated scripts: `Assets/Scripts/PlayerController.cs`, `CameraFollow.cs`, `Collectible.cs`, `GameManager.cs`\n" +
            $"- Auto scene builder: `Assets/Editor/NexPilotSceneBuilder.cs` (auto-creates `Assets/Scenes/Main.unity` on first open)\n" +
            $"- Imported 3D models: {imported} (drop additional Blender `.glb`/`.fbx` exports into `Assets/Models/`)\n" +
            $"- Controls: `WASD` / Arrows move, `Space` jump, `R` reset\n");

        if (!launchIfInstalled)
            return new UnityRunResult(true, $"Created Unity project at {projectDir}.", projectDir, false, imported);

        try
        {
            if (editorExe is not null)
            {
                Process.Start(new ProcessStartInfo(editorExe, $"-projectPath \"{projectDir}\"") { UseShellExecute = true });
                return new UnityRunResult(true, $"Created Unity project and launched Unity Editor ({imported} model(s) imported).", projectDir, true, imported);
            }
            var hubExe = FindUnityHubExecutable();
            if (hubExe is not null)
            {
                Process.Start(new ProcessStartInfo(hubExe) { UseShellExecute = true });
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{projectDir}\"") { UseShellExecute = true });
                return new UnityRunResult(true, $"Created Unity project at {projectDir}. Open it from Unity Hub.", projectDir, true, imported);
            }
            return new UnityRunResult(false,
                $"Created Unity project at {projectDir}, but Unity Editor is not installed. Install Unity Hub via: winget install --id Unity.UnityHub --exact",
                projectDir, false, imported);
        }
        catch (Exception ex)
        {
            return new UnityRunResult(false, $"Created project, but failed to launch Unity: {ex.Message}", projectDir, false, imported);
        }
    }
}
