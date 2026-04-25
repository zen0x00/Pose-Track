using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

// Receives pose packets over UDP on a background thread and exposes the
// latest landmarks to the main thread. Attach to a GameObject in the scene.
public class PoseReceiver : MonoBehaviour
{
    public int port = 5005;

    [Serializable] public class Landmark { public string name; public float x; public float y; public float z; public float confidence; }
    [Serializable] public class Packet { public int frame_id; public double timestamp; public Landmark[] landmarks; }

    public Packet Latest { get; private set; }
    public bool HasNew { get; private set; }

    UdpClient _client;
    Thread _thread;
    volatile bool _running;
    readonly object _lock = new object();
    Packet _pending;

    void Start()
    {
        _client = new UdpClient(port);
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true };
        _thread.Start();
    }

    void Loop()
    {
        var ep = new IPEndPoint(IPAddress.Any, port);
        while (_running)
        {
            try
            {
                var data = _client.Receive(ref ep);
                var json = Encoding.UTF8.GetString(data);
                var pkt = JsonUtility.FromJson<Packet>(json);
                lock (_lock) { _pending = pkt; }
            }
            catch (SocketException) { break; }
            catch (Exception e) { Debug.LogWarning("PoseReceiver: " + e.Message); }
        }
    }

    void Update()
    {
        lock (_lock)
        {
            if (_pending != null)
            {
                Latest = _pending;
                _pending = null;
                HasNew = true;
            }
            else HasNew = false;
        }
    }

    void OnDestroy()
    {
        _running = false;
        try { _client?.Close(); } catch { }
        try { _thread?.Join(200); } catch { }
    }
}
