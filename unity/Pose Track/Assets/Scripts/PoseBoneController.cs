using UnityEngine;

[RequireComponent(typeof(PoseReceiver))]
public class PoseBoneController : MonoBehaviour
{
    public Transform modelRoot;

    public float minConfidence = 0.3f;
    public float smoothing = 0.5f;
    public float scale = 4f;
    public bool flipX = false;

    PoseReceiver _recv;
    Transform _leftArm, _rightArm;

    void Start()
    {
        _recv = GetComponent<PoseReceiver>();
        
        _leftArm = FindBone(modelRoot, "LeftArm");
        _rightArm = FindBone(modelRoot, "RightArm");

        Debug.Log("=== PoseBoneController Start ===");
        Debug.Log("ModelRoot: " + (modelRoot ? modelRoot.name : "NULL"));
        Debug.Log("PoseReceiver: " + (_recv ? "found" : "NULL"));
        Debug.Log("LeftArm: " + (_leftArm ? _leftArm.name : "NULL"));
        Debug.Log("RightArm: " + (_rightArm ? _rightArm.name : "NULL"));
    }

    Transform FindBone(Transform root, string name)
    {
        if (!root) return null;
        for (int i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i);
            if (child.name.Contains(name)) return child;
        }
        return null;
    }

    Vector3 ToWorld(PoseReceiver.Landmark lm)
    {
        float x = (lm.x - 0.5f) * scale;
        float y = (0.5f - lm.y) * scale;
        if (flipX) x = -x;
        return new Vector3(x, y, 0f);
    }

    void Update()
    {
        var pkt = _recv?.Latest;
        if (pkt == null || pkt.landmarks == null) 
        {
            Debug.Log("No packet received");
            return;
        }

        Debug.Log("Packet received, landmarks: " + pkt.landmarks.Length);

        Vector3 leftWrist = Vector3.zero;
        Vector3 rightWrist = Vector3.zero;

        for (int i = 0; i < pkt.landmarks.Length; i++)
        {
            var lm = pkt.landmarks[i];
            if (lm.confidence < minConfidence) continue;
            
            if (lm.name == "left_wrist") leftWrist = ToWorld(lm);
            else if (lm.name == "right_wrist") rightWrist = ToWorld(lm);
        }

        Debug.Log($"LeftWrist: {leftWrist}, RightWrist: {rightWrist}");

        if (_leftArm) _leftArm.position = leftWrist;
        if (_rightArm) _rightArm.position = rightWrist;
    }
}