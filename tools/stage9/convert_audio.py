# -*- coding: utf-8 -*-
"""
Stage 9: convert 8 user-supplied audio files into 44.1 kHz / 16-bit stereo WAV files
with neutral, simple names, inside the project audio folder (stage9/audio).
Source files are only read, never modified. The WAVs are installed into the game by
tools/stage6/install_plugin.ps1.

Put your own files into ELLEN_MUSIC_DIR (default: ~/Music/EllenJoeMusic) named:
  track1.mp3, track2_frozone.mp3, track3.mp3, track4.mp3, track5.mp3, track6.mp3,
  track7.mp3, track8_chalice.mp3   (any extension supported by PyAV / ffmpeg works).

Output names are the keys used by the plugin's clip table (EllenMusic.cs), where the
file <name>.wav is the replacement for the game AudioClip whose name is <name>.
"""
import os
import sys
import io
import json

import av
import numpy as np
import soundfile as sf

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8', errors='replace')

SRC_DIR = os.environ.get("ELLEN_MUSIC_DIR",
    os.path.join(os.path.expanduser("~"), "Music", "EllenJoeMusic"))
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT_DIR = os.path.join(ROOT, "stage9", "audio")

# source mp3 (exact file name) -> neutral wav base name (no spaces)
TRACKS = [
    ("track1.mp3", "track1"),
    ("track2_frozone.mp3", "track2_frozone"),
    ("track3.mp3", "track3"),
    ("track4.mp3", "track4"),
    ("track5.mp3", "track5"),
    ("track6.mp3", "track6"),
    ("track7.mp3", "track7"),
    ("track8_chalice.mp3", "track8_chalice"),
]

OUT_RATE = 44100
OUT_CH = 2


def _ffmpeg_decode(path):
    """Fallback: decode with the bundled ffmpeg binary (imageio_ffmpeg) to f32le stereo 44.1k."""
    import subprocess
    import imageio_ffmpeg
    exe = imageio_ffmpeg.get_ffmpeg_exe()
    cmd = [exe, "-v", "error", "-nostdin", "-i", path, "-vn", "-f", "f32le", "-ac", "2",
           "-ar", str(OUT_RATE), "pipe:1"]
    p = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if p.returncode != 0 or len(p.stdout) < 8:
        raise RuntimeError("ffmpeg failed: " + p.stderr.decode("utf-8", "replace")[:300])
    x = np.frombuffer(p.stdout, dtype="<f4").reshape(-1, 2).copy()
    return x.astype(np.float32, copy=False)


def decode(path):
    """Decode any MP3 to float32 stereo at OUT_RATE. Returns (n, 2) float in [-1,1]."""
    try:
        with av.open(path) as c:
            st = c.streams.audio[0]
            res = av.AudioResampler(format="fltp", layout="stereo", rate=OUT_RATE)
            chunks = []
            for fr in c.decode(st):
                for of in res.resample(fr):
                    a = of.to_ndarray()  # (channels, samples) float32
                    if a.ndim == 1:
                        a = a.reshape(1, -1)
                    if a.shape[0] == 1:
                        a = np.vstack([a, a])
                    chunks.append(a.T.copy())
            for of in res.resample(None):
                a = of.to_ndarray()
                if a.ndim == 1:
                    a = a.reshape(1, -1)
                if a.shape[0] == 1:
                    a = np.vstack([a, a])
                chunks.append(a.T.copy())
        x = np.concatenate(chunks, axis=0) if chunks else np.zeros((0, 2), np.float32)
        return x.astype(np.float32, copy=False)
    except Exception as e:
        print("  pyav decode failed (" + str(e)[:80] + "), using bundled ffmpeg")
        return _ffmpeg_decode(path)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    for f in os.listdir(OUT_DIR):
        p = os.path.join(OUT_DIR, f)
        if f.endswith(".wav") or f.endswith(".md5"):
            os.remove(p)
    report = []
    for src, name in TRACKS:
        sp = os.path.join(SRC_DIR, src)
        if not os.path.exists(sp):
            raise SystemExit("missing source: " + sp)
        x = decode(sp)
        peak = float(np.abs(x).max()) if x.size else 0.0
        # gentle safety limiter only if there is inter-sample overshoot risk: scale peaks > 0.985
        if peak > 0.985:
            x = x * (0.985 / peak)
        # short fade-in/out to avoid clicks at loop points (5 ms each)
        n = x.shape[0]
        f = min(int(OUT_RATE * 0.005), n // 4)
        if f > 0:
            ramp = np.linspace(0.0, 1.0, f, dtype=np.float32)[:, None]
            x[:f] *= ramp
            x[-f:] *= ramp[::-1]
        pcm = np.clip(np.rint(x * 32767.0), -32768, 32767).astype("<i2")
        out = os.path.join(OUT_DIR, name + ".wav")
        sf.write(out, pcm, OUT_RATE, subtype="PCM_16", format="WAV")
        dur = n / float(OUT_RATE)
        report.append(dict(src=src, name=name, dur=round(dur, 2), peak=round(peak, 4),
                           size=os.path.getsize(out)))
        print("%-10s <- %-60s %6.2fs  peak=%.3f  %d bytes" % (name, src[:60], dur, peak, os.path.getsize(out)))
    tot = sum(r["size"] for r in report)
    print("total %d files, %.1f MB -> %s" % (len(report), tot / 1048576.0, OUT_DIR))
    with open(os.path.join(ROOT, "stage9", "audio_manifest.json"), "w", encoding="utf-8") as fh:
        json.dump(report, fh, ensure_ascii=False, indent=1)


if __name__ == "__main__":
    main()
