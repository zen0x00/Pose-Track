using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(PoseReceiver))]
public class SkeletonRenderer : MonoBehaviour
{
  public float scale = 4f;
  public float minConfidence = 0.3f;
  public float jointSize = 0.08f;
  public Material lineMaterial;

  static readonly string[] Names = {
        "nose","left_eye","right_eye","left_ear","right_ear",
        "left_shoulder","right_shoulder","left_elbow","right_elbow",
        "left_wrist","right_wrist","left_hip","right_hip",
        "left_knee","right_knee","left_ankle","right_ankle",
    };

  // MoveNet skeleton edges (pairs of keypoint indices).
  static readonly int[,] Edges = {
        {0,1},{0,2},{1,3},{2,4},
        {5,6},{5,7},{7,9},{6,8},{8,10},
        {5,11},{6,12},{11,12},
        {11,13},{13,15},{12,14},{14,16},
    };

  PoseReceiver _recv;
  Transform[] _joints;
  LineRenderer[] _bones;

  void Awake()
  {
    _recv = GetComponent<PoseReceiver>();
    _joints = new Transform[Names.Length];
    for (int i = 0; i < Names.Length; i++)
    {
      var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
      go.name = "joint_" + Names[i];
      go.transform.SetParent(transform, false);
      go.transform.localScale = Vector3.one * jointSize;
      Destroy(go.GetComponent<Collider>());
      _joints[i] = go.transform;
    }

    int n = Edges.GetLength(0);
    _bones = new LineRenderer[n];
    var mat = lineMaterial != null ? lineMaterial : new Material(Shader.Find("Sprites/Default"));
    for (int i = 0; i < n; i++)
    {
      var go = new GameObject("bone_" + i);
      go.transform.SetParent(transform, false);
      var lr = go.AddComponent<LineRenderer>();
      lr.material = mat;
      lr.startWidth = lr.endWidth = 0.03f;
      lr.positionCount = 2;
      lr.useWorldSpace = false;
      _bones[i] = lr;
    }
  }

  Vector3 ToLocal(PoseReceiver.Landmark lm)
  {
    // image coords: x right, y down in [0,1]; center and flip.
    float x = (lm.x - 0.5f) * scale;
    float y = (0.5f - lm.y) * scale;
    return new Vector3(x, y, 0f);
  }

  void Update()
  {
    var pkt = _recv.Latest;
    if (pkt == null || pkt.landmarks == null) return;

    var pos = new Vector3[Names.Length];
    var vis = new bool[Names.Length];
    for (int i = 0; i < Names.Length && i < pkt.landmarks.Length; i++)
    {
      var lm = pkt.landmarks[i];
      vis[i] = lm.confidence >= minConfidence;
      pos[i] = ToLocal(lm);
      _joints[i].gameObject.SetActive(vis[i]);
      if (vis[i]) _joints[i].localPosition = pos[i];
    }

    int n = Edges.GetLength(0);
    for (int i = 0; i < n; i++)
    {
      int a = Edges[i, 0], b = Edges[i, 1];
      bool show = vis[a] && vis[b];
      _bones[i].enabled = show;
      if (show)
      {
        _bones[i].SetPosition(0, pos[a]);
        _bones[i].SetPosition(1, pos[b]);
      }
    }
  }
}
