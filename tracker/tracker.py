#!/usr/bin/env python3
"""Webcam -> MoveNet Lightning -> UDP JSON landmarks."""
import argparse, json, socket, struct, time, os, sys, urllib.request
import cv2
import numpy as np
import onnxruntime as ort

KEYPOINTS = [
    "nose","left_eye","right_eye","left_ear","right_ear",
    "left_shoulder","right_shoulder","left_elbow","right_elbow",
    "left_wrist","right_wrist","left_hip","right_hip",
    "left_knee","right_knee","left_ankle","right_ankle",
]

EDGES = [
    (0,1),(0,2),(1,3),(2,4),
    (5,6),(5,7),(7,9),(6,8),(8,10),
    (5,11),(6,12),(11,12),
    (11,13),(13,15),(12,14),(14,16),
]

MODEL_URL = "https://huggingface.co/Xenova/movenet-singlepose-lightning/resolve/main/onnx/model.onnx"
MODEL_INPUT_SIZE = 192

def install_parent_death_signal():
    # Linux-only: ask the kernel to send us SIGTERM when our parent (Unity) dies.
    # This makes the tracker impossible to orphan — even kill -9 on Unity frees the webcam.
    if sys.platform != "linux":
        return
    try:
        import ctypes, signal
        PR_SET_PDEATHSIG = 1
        libc = ctypes.CDLL("libc.so.6", use_errno=True)
        libc.prctl(PR_SET_PDEATHSIG, signal.SIGTERM, 0, 0, 0)
        # Edge case: if the parent died between spawn and this call, exit now.
        if os.getppid() == 1:
            os._exit(0)
    except Exception as e:
        print("pdeathsig install failed:", e, file=sys.stderr)

def asset_dir():
    # When bundled by PyInstaller, data files are extracted to sys._MEIPASS.
    if getattr(sys, "frozen", False):
        return getattr(sys, "_MEIPASS", os.path.dirname(sys.executable))
    return os.path.dirname(os.path.abspath(__file__))

def load_config():
    # Prefer a config.json next to the executable (user-editable), fall back to bundled one.
    candidates = []
    if getattr(sys, "frozen", False):
        candidates.append(os.path.join(os.path.dirname(sys.executable), "config.json"))
    candidates.append(os.path.join(asset_dir(), "config.json"))
    for path in candidates:
        if os.path.exists(path):
            with open(path) as f:
                return json.load(f)
    raise FileNotFoundError("config.json not found")

def ensure_model(path):
    if os.path.exists(path):
        return
    print(f"Downloading MoveNet Lightning ONNX to {path}...")
    urllib.request.urlretrieve(MODEL_URL, path)

def draw_preview(frame, kps, pad_top, pad_left, square):
    h, w = frame.shape[:2]
    pts = []
    for i in range(17):
        y, x, s = kps[i]
        px = int(x * square - pad_left)
        py = int(y * square - pad_top)
        pts.append((px, py, s))
        if s > 0.3 and 0 <= px < w and 0 <= py < h:
            cv2.circle(frame, (px, py), 4, (0, 255, 0), -1)
    for a, b in EDGES:
        if pts[a][2] > 0.3 and pts[b][2] > 0.3:
            cv2.line(frame, pts[a][:2], pts[b][:2], (0, 200, 255), 2)

def wrist_pose_states(kp, min_conf, y_margin):
    """Return (lock_pose, unlock_pose) from asymmetric one-hand-up gestures.

    lock_pose: right hand up, left hand down.
    unlock_pose: left hand up, right hand down.
    """
    ls = kp[5]   # left_shoulder
    rs = kp[6]   # right_shoulder
    lw = kp[9]   # left_wrist
    rw = kp[10]  # right_wrist
    lh = kp[11]  # left_hip
    rh = kp[12]  # right_hip

    req = (ls[2] >= min_conf and rs[2] >= min_conf and
           lw[2] >= min_conf and rw[2] >= min_conf and
           lh[2] >= min_conf and rh[2] >= min_conf)
    if not req:
        return False, False

    right_up = rw[0] < (rs[0] - y_margin)
    right_down = rw[0] > (rh[0] + y_margin)
    left_up = lw[0] < (ls[0] - y_margin)
    left_down = lw[0] > (lh[0] + y_margin)

    lock_pose = right_up and left_down
    unlock_pose = left_up and right_down
    return lock_pose, unlock_pose

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--preview", action="store_true", help="show OpenCV window with overlay")
    ap.add_argument("--no-send", action="store_true", help="skip UDP sending")
    args = ap.parse_args()
    install_parent_death_signal()
    cfg = load_config()
    model_path = cfg["model_path"]
    if not os.path.isabs(model_path):
        model_path = os.path.join(asset_dir(), model_path)
    ensure_model(model_path)

    sess = ort.InferenceSession(model_path, providers=["CPUExecutionProvider"])
    in_name = sess.get_inputs()[0].name
    in_shape = sess.get_inputs()[0].shape
    in_size = int(in_shape[1]) if isinstance(in_shape[1], int) else MODEL_INPUT_SIZE
    in_type = sess.get_inputs()[0].type  # e.g. 'tensor(float)' or 'tensor(int32)'

    cap = cv2.VideoCapture(cfg["camera_index"])
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, cfg["width"])
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, cfg["height"])
    if not cap.isOpened():
        print("ERROR: cannot open camera", cfg["camera_index"], file=sys.stderr)
        sys.exit(1)

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    dst = (cfg["host"], int(cfg["port"]))
    alpha = float(cfg["smoothing"])
    target_dt = 1.0 / float(cfg["infer_fps"])

    preview_enabled = bool(cfg.get("preview_enabled", False))
    preview_dst = (cfg["host"], int(cfg.get("preview_port", 5006)))
    preview_width = int(cfg.get("preview_width", 320))
    preview_q = int(cfg.get("preview_jpeg_quality", 60))

    lock_enabled = bool(cfg.get("lock_enabled", True))
    lock_max_jump = float(cfg.get("lock_max_jump", 0.2))
    lock_relock_seconds = float(cfg.get("lock_relock_seconds", 1.0))
    lock_min_conf = float(cfg.get("lock_min_confidence", 0.3))
    manual_lock_enabled = bool(cfg.get("manual_lock_enabled", True))
    lock_pose_hold_frames = int(cfg.get("lock_pose_hold_frames", 8))
    unlock_pose_hold_frames = int(cfg.get("unlock_pose_hold_frames", 8))
    gesture_min_conf = float(cfg.get("gesture_min_confidence", 0.4))
    gesture_y_margin = float(cfg.get("gesture_y_margin", 0.02))
    lock_center = None          # (y, x) of the locked torso center
    lock_last_seen = 0.0        # timestamp of last accepted frame
    manual_locked = False
    lock_pose_streak = 0
    unlock_pose_streak = 0

    def torso_center(kp):
        # indices: 5=L shoulder, 6=R shoulder, 11=L hip, 12=R hip
        pts = [kp[i] for i in (5, 6, 11, 12) if kp[i][2] >= lock_min_conf]
        if len(pts) < 2:
            return None
        ys = sum(p[0] for p in pts) / len(pts)
        xs = sum(p[1] for p in pts) / len(pts)
        return (ys, xs)

    smoothed = None
    frame_id = 0
    last = 0.0
    t_report = time.time()
    frames_since = 0

    while True:
        now = time.time()
        if now - last < target_dt:
            time.sleep(max(0, target_dt - (now - last)))
        last = time.time()

        ok, frame = cap.read()
        if not ok:
            continue

        img = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
        h, w = img.shape[:2]
        # square pad
        m = max(h, w)
        top = (m - h) // 2
        left = (m - w) // 2
        padded = cv2.copyMakeBorder(img, top, m-h-top, left, m-w-left, cv2.BORDER_CONSTANT)
        square = m
        resized = cv2.resize(padded, (in_size, in_size))
        if "float" in in_type:
            tensor = resized.astype(np.float32)[None]
        else:
            tensor = resized.astype(np.int32)[None]

        outputs = sess.run(None, {in_name: tensor})
        kps = np.array(outputs[0]).reshape(17, 3)  # y,x,score

        if manual_lock_enabled:
            pose_lock, pose_unlock = wrist_pose_states(kps, gesture_min_conf, gesture_y_margin)
            lock_pose_streak = lock_pose_streak + 1 if pose_lock else 0
            unlock_pose_streak = unlock_pose_streak + 1 if pose_unlock else 0

            if (not manual_locked) and lock_pose_streak >= lock_pose_hold_frames:
                center_now = torso_center(kps)
                if center_now is not None:
                    manual_locked = True
                    lock_center = center_now
                    lock_last_seen = time.time()
                lock_pose_streak = 0
            elif manual_locked and unlock_pose_streak >= unlock_pose_hold_frames:
                manual_locked = False
                lock_center = None
                lock_last_seen = 0.0
                unlock_pose_streak = 0

        # Person lock: reject frames whose torso jumped too far from the lock.
        # Re-lock automatically after lock_relock_seconds without an accepted frame.
        accepted = True
        if lock_enabled:
            center = torso_center(kps)
            now_t = time.time()
            if center is None:
                accepted = False
            elif lock_center is None:
                lock_center = center
                lock_last_seen = now_t
            elif (not manual_locked) and (now_t - lock_last_seen) > lock_relock_seconds:
                # Auto mode: re-acquire after timeout.
                lock_center = center
                lock_last_seen = now_t
            else:
                dy = center[0] - lock_center[0]
                dx = center[1] - lock_center[1]
                dist = (dy * dy + dx * dx) ** 0.5
                if dist <= lock_max_jump:
                    # accept and gently update the lock toward the new center
                    lock_center = (0.7 * lock_center[0] + 0.3 * center[0],
                                   0.7 * lock_center[1] + 0.3 * center[1])
                    lock_last_seen = now_t
                else:
                    accepted = False

        if not accepted:
            # Drop this frame: reuse previously smoothed pose so downstream stays stable.
            if smoothed is None:
                continue
        else:
            if smoothed is None:
                smoothed = kps.copy()
            else:
                smoothed = alpha * smoothed + (1 - alpha) * kps

        landmarks = []
        for i, name in enumerate(KEYPOINTS):
            y, x, s = smoothed[i]
            landmarks.append({
                "name": name,
                "x": float(x),
                "y": float(y),
                "confidence": float(s),
            })

        pkt = {
            "frame_id": frame_id,
            "timestamp": time.time(),
            "landmarks": landmarks,
            "manual_locked": manual_locked,
            "accepted": accepted,
        }
        if not args.no_send:
            try:
                sock.sendto(json.dumps(pkt).encode("utf-8"), dst)
            except OSError as e:
                print("send error:", e, file=sys.stderr)

            if preview_enabled:
                ph, pw = frame.shape[:2]
                if pw != preview_width:
                    ratio = preview_width / float(pw)
                    small = cv2.resize(frame, (preview_width, int(ph * ratio)))
                else:
                    small = frame
                ok2, enc = cv2.imencode(".jpg", small, [int(cv2.IMWRITE_JPEG_QUALITY), preview_q])
                if ok2:
                    data = enc.tobytes()
                    if len(data) <= 65000:
                        header = struct.pack("<IHH", frame_id & 0xFFFFFFFF, small.shape[1], small.shape[0])
                        try:
                            sock.sendto(header + data, preview_dst)
                        except OSError:
                            pass

        if args.preview:
            draw_preview(frame, smoothed, top, left, square)
            cv2.imshow("pose-tracker (q to quit)", frame)
            if cv2.waitKey(1) & 0xFF == ord("q"):
                break

        frame_id += 1
        frames_since += 1
        if time.time() - t_report >= 1.0:
            top_kp = max(smoothed, key=lambda r: r[2])
            print(f"fps={frames_since} frame={frame_id} top_conf={top_kp[2]:.2f}", flush=True)
            frames_since = 0
            t_report = time.time()

    cap.release()
    if args.preview:
        cv2.destroyAllWindows()

if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
