using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

// Receives JPEG webcam frames over UDP and renders them to a RawImage.
// Packet format: 4-byte frame_id (LE uint32) + 2-byte width + 2-byte height + JPEG bytes.
public class PreviewReceiver : MonoBehaviour
{
    public int port = 5006;
    public RawImage target;

    UdpClient _client;
    Thread _thread;
    volatile bool _running;
    readonly object _lock = new object();
    byte[] _pendingJpeg;
    Texture2D _tex;
    int _rxCount;
    int _decodeFailCount;
    float _lastLog;

    void Start()
    {
        try
        {
            _client = new UdpClient(port);
        }
        catch (SocketException e)
        {
            Debug.LogError("PreviewReceiver: cannot bind port " + port + " — " + e.Message);
            return;
        }
        if (target == null)
            Debug.LogWarning("PreviewReceiver: target RawImage is not assigned in the Inspector.");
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
                if (data.Length < 8) continue;
                // skip header (8 bytes), take JPEG
                int jpegLen = data.Length - 8;
                var jpeg = new byte[jpegLen];
                System.Buffer.BlockCopy(data, 8, jpeg, 0, jpegLen);
                System.Threading.Interlocked.Increment(ref _rxCount);
                lock (_lock) { _pendingJpeg = jpeg; }
            }
            catch (SocketException) { break; }
            catch (System.Exception e) { Debug.LogWarning("PreviewReceiver: " + e.Message); }
        }
    }

    void Update()
    {
        if (Time.unscaledTime - _lastLog >= 2f)
        {
            _lastLog = Time.unscaledTime;
            Debug.Log($"PreviewReceiver: port={port} rx={_rxCount} decodeFails={_decodeFailCount} target={(target!=null?"set":"null")}");
        }

        byte[] jpeg = null;
        lock (_lock) { if (_pendingJpeg != null) { jpeg = _pendingJpeg; _pendingJpeg = null; } }
        if (jpeg == null) return;

        if (_tex == null) _tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
        if (!_tex.LoadImage(jpeg))
        {
            _decodeFailCount++;
            return;
        }
        if (target != null)
        {
            target.texture = _tex;
            target.color = Color.white; // ensure tint isn't hiding the image
        }
    }

    void OnDestroy()
    {
        _running = false;
        try { _client?.Close(); } catch { }
        try { _thread?.Join(200); } catch { }
        if (_tex != null) Destroy(_tex);
    }
}
