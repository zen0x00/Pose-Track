using System.Diagnostics;
using System.IO;
using UnityEngine;

// Launches the pose tracker as a hidden child process when the game starts,
// and kills it on quit. Place the tracker binary in StreamingAssets/tracker/.
public class TrackerProcess : MonoBehaviour
{
  [Tooltip("Executable name inside StreamingAssets/tracker/ (no extension on Linux/Mac).")]
  public string executableName = "pose_tracker";

  [Tooltip("Extra command-line args passed to the tracker.")]
  public string arguments = "";

  [Tooltip("In Editor, run tracker.py via python3 if executable is missing.")]
  public bool allowPythonFallbackInEditor = true;

  [Tooltip("Python executable used for Editor fallback.")]
  public string pythonCommand = "python3";

  [Tooltip("Tracker script filename used for Editor fallback.")]
  public string trackerScriptName = "tracker.py";

  Process _proc;

  void Awake()
  {
    DontDestroyOnLoad(gameObject);
    StartTracker();
  }

  void StartTracker()
  {
    if (!TryBuildStartInfo(out var psi, out var launchLabel))
    {
      return;
    }

    psi.UseShellExecute = false;
    psi.CreateNoWindow = true;
    psi.RedirectStandardOutput = true;
    psi.RedirectStandardError = true;

    try
    {
      _proc = Process.Start(psi);
      _proc.OutputDataReceived += (_, e) =>
      {
        if (!string.IsNullOrEmpty(e.Data)) UnityEngine.Debug.Log("[tracker] " + e.Data);
      };
      _proc.ErrorDataReceived += (_, e) =>
      {
        if (!string.IsNullOrEmpty(e.Data)) UnityEngine.Debug.LogError("[tracker] " + e.Data);
      };
      _proc.BeginOutputReadLine();
      _proc.BeginErrorReadLine();
      UnityEngine.Debug.Log("TrackerProcess: started " + launchLabel + " pid " + _proc.Id);
    }
    catch (System.Exception e)
    {
      UnityEngine.Debug.LogError("TrackerProcess: failed to start: " + e.Message);
    }
  }

  bool TryBuildStartInfo(out ProcessStartInfo psi, out string launchLabel)
  {
    string exe = ResolveExecutable();
    if (File.Exists(exe))
    {
      psi = new ProcessStartInfo
      {
        FileName = exe,
        Arguments = arguments,
        WorkingDirectory = Path.GetDirectoryName(exe),
      };
      launchLabel = exe;
      return true;
    }

    if (allowPythonFallbackInEditor && Application.isEditor)
    {
      string editorPython = ResolvePythonCommandForEditor();
      foreach (var scriptPath in ResolveEditorScriptCandidates())
      {
        if (!File.Exists(scriptPath)) continue;
        string scriptArgs = string.IsNullOrWhiteSpace(arguments) ? scriptPath : scriptPath + " " + arguments;
        psi = new ProcessStartInfo
        {
          FileName = editorPython,
          Arguments = scriptArgs,
          WorkingDirectory = Path.GetDirectoryName(scriptPath),
        };
        launchLabel = editorPython + " " + scriptPath;
        return true;
      }
    }

    UnityEngine.Debug.LogError(
      "TrackerProcess: tracker executable not found at " + exe +
      ". In Editor fallback also failed to find " + trackerScriptName +
      ". Ensure StreamingAssets/tracker is populated, or keep tracker source at repo-root/tracker/."
    );
    psi = null;
    launchLabel = string.Empty;
    return false;
  }

  string[] ResolveEditorScriptCandidates()
  {
    string streamingScript = Path.Combine(Application.streamingAssetsPath, "tracker", trackerScriptName);
    string repoRootScript = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "tracker", trackerScriptName));
    string projectSiblingScript = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "tracker", trackerScriptName));
    return new[] { streamingScript, repoRootScript, projectSiblingScript };
  }

  string ResolvePythonCommandForEditor()
  {
    string repoRootVenvPython = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".venv", "bin", "python"));
    string projectVenvPython = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".venv", "bin", "python"));
    if (File.Exists(repoRootVenvPython)) return repoRootVenvPython;
    if (File.Exists(projectVenvPython)) return projectVenvPython;
    return pythonCommand;
  }

  string ResolveExecutable()
  {
    string dir = Path.Combine(Application.streamingAssetsPath, "tracker");
    string name = executableName;
#if UNITY_STANDALONE_WIN
        if (!name.EndsWith(".exe")) name += ".exe";
#endif
    return Path.Combine(dir, name);
  }

  void OnApplicationQuit() { Stop(); }
  void OnDestroy() { Stop(); }

  void Stop()
  {
    if (_proc == null) return;
    try
    {
      if (!_proc.HasExited)
      {
        _proc.Kill();
        if (!_proc.WaitForExit(1500))
          UnityEngine.Debug.LogWarning("TrackerProcess: child did not exit within 1.5s");
      }
    }
    catch (System.Exception e)
    {
      UnityEngine.Debug.LogWarning("TrackerProcess.Stop: " + e.Message);
    }
    _proc = null;
  }
}
