using UnityEngine;

[RequireComponent(typeof(PoseReceiver))]
public class PoseAction : MonoBehaviour
{
    public Transform targetModel;
    PoseReceiver _recv;

    void Awake() { _recv = GetComponent<PoseReceiver>(); }

    void Update()
    {
        var p = _recv.Latest;
        if (p == null) return;

        var ls = Find(p, "left_shoulder");
        var lw = Find(p, "left_wrist");
        var rs = Find(p, "right_shoulder");
        var rw = Find(p, "right_wrist");
        if (ls == null || lw == null || rs == null || rw == null) return;

        bool leftTracked = lw.confidence > 0.3f;
        bool rightTracked = rw.confidence > 0.3f;

        bool leftUp = leftTracked && lw.y < ls.y - 0.05f;
        bool rightUp = rightTracked && rw.y < rs.y - 0.05f;

        bool handsUp = leftUp && rightUp; 

        if (targetModel != null)
        {
            var rend = targetModel.GetComponent<Renderer>();
            if (rend != null)
            {
                rend.material.color = handsUp ? Color.green : Color.red;
            }
        }
    }

    PoseReceiver.Landmark Find(PoseReceiver.Packet p, string name)
    {
        foreach (var l in p.landmarks) if (l.name == name) return l;
        return null;
    }
}
