"""Cuts the video: each scene's frame, its narration, and subtitles timed sentence by sentence from ElevenLabs'
character timings. Usage: python -I build.py <video_dir>  (expects frames/, audio/; writes faraday-demo.mp4)"""
import json, os, re, subprocess, sys
from PIL import Image, ImageDraw, ImageFont
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from scenes import SCENES

V = sys.argv[1]
CLEAN = "--clean" in sys.argv[2:]      # no burned-in subtitles; the .srt carries them
NAME = "faraday-demo-clean" if CLEAN else "faraday-demo"
WORK = f"{V}/work"
os.makedirs(WORK, exist_ok=True)
LEAD, TAIL = 0.35, 0.65                     # silence before and after each scene's narration
SUB = ImageFont.truetype("C:/Windows/Fonts/OpenSans-Regular.ttf", 40)


def sentences(text):
    """(start, end) character spans of each sentence."""
    spans, start = [], 0
    for m in re.finditer(r"[.!?](?=\s|$)", text):
        spans.append((start, m.end())); start = m.end()
        while start < len(text) and text[start] == " ": start += 1
    return spans


def wrap(d, text, width):
    lines, line = [], ""
    for word in text.split():
        trial = (line + " " + word).strip()
        if d.textlength(trial, font=SUB) <= width: line = trial
        else: lines.append(line); line = word
    return lines + [line]


def subtitled(frame, text):
    img = Image.open(frame).convert("RGB")
    if text:
        d = ImageDraw.Draw(img)
        lines = wrap(d, text, 1640)
        y = 1080 - 40 - len(lines) * 54
        for i, line in enumerate(lines):
            w = d.textlength(line, font=SUB)
            x = (1920 - w) / 2
            d.rounded_rectangle([x - 18, y + i * 54 - 4, x + w + 18, y + i * 54 + 54], 10, fill=(0, 0, 0))
        for i, line in enumerate(lines):
            w = d.textlength(line, font=SUB)
            d.text(((1920 - w) / 2, y + i * 54), line, font=SUB, fill=(255, 255, 255))
    return img


parts, total, cues = [], 0.0, []


def stamp(t):
    ms = round(t * 1000)
    return f"{ms // 3600000:02}:{ms // 60000 % 60:02}:{ms // 1000 % 60:02},{ms % 1000:03}"


for scene in SCENES:
    sid = scene["id"]
    al = json.load(open(f"{V}/audio/{sid}.json", encoding="utf-8"))
    chars, starts, ends = al["characters"], al["character_start_times_seconds"], al["character_end_times_seconds"]
    said = "".join(chars)
    assert said == scene["say"], sid
    say_spans, show_spans = sentences(scene["say"]), sentences(scene["show"])
    assert len(say_spans) == len(show_spans), sid
    speech = ends[-1]
    length = LEAD + speech + TAIL
    # Segments: (until, subtitle). A subtitle stays up until the next sentence starts.
    cuts = [LEAD + starts[a] for a, _ in say_spans]
    segs = [(cuts[0], "")]
    for i, (a, b) in enumerate(show_spans):
        until = cuts[i + 1] if i + 1 < len(cuts) else LEAD + speech + 0.3
        segs.append((until, scene["show"][a:b]))
    segs.append((length, ""))
    clips, t = [], 0.0
    for k, (until, text) in enumerate(segs):
        if until - t < 0.01: continue
        png, clip = f"{WORK}/{sid}-{k}.png", f"{WORK}/{sid}-{k}.mp4"
        subtitled(f"{V}/frames/{scene['frame']}.png", "" if CLEAN else text).save(png)
        if text: cues.append((total + t, total + until, text))
        subprocess.run(["ffmpeg", "-y", "-nostdin", "-loglevel", "error", "-loop", "1", "-framerate", "30", "-i", png,
                        "-t", f"{until - t:.3f}", "-c:v", "libx264", "-tune", "stillimage", "-pix_fmt", "yuv420p",
                        "-crf", "18", clip], check=True, timeout=120, cwd=WORK)
        clips.append(clip)
        t = until
    open(f"{WORK}/{sid}.txt", "w").write("".join(f"file '{c}'\n" for c in clips))
    out = f"{WORK}/{sid}.mp4"
    subprocess.run(["ffmpeg", "-y", "-nostdin", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", f"{WORK}/{sid}.txt",
                    "-i", f"{V}/audio/{sid}.mp3",
                    "-af", f"adelay={int(LEAD*1000)}:all=1,apad=whole_dur={length:.3f},aresample=48000",
                    "-map", "0:v", "-map", "1:a", "-c:v", "copy", "-c:a", "aac", "-ac", "2", "-b:a", "192k",
                    "-t", f"{length:.3f}", out], check=True, timeout=120, cwd=WORK)
    parts.append(out)
    total += float(subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", out],
                                  capture_output=True, text=True, check=True).stdout)
    print(f"{sid}: {length:.1f} s")

open(f"{WORK}/all.txt", "w").write("".join(f"file '{p}'\n" for p in parts))
subprocess.run(["ffmpeg", "-y", "-nostdin", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", f"{WORK}/all.txt",
                "-c", "copy", "-movflags", "+faststart", f"{V}/{NAME}.mp4"], check=True, timeout=120, cwd=WORK)
with open(f"{V}/faraday-demo.srt", "w", encoding="utf-8") as f:
    for i, (a, b, text) in enumerate(cues, 1):
        f.write(f"{i}\n{stamp(a)} --> {stamp(b)}\n{text}\n\n")
print(f"total {total:.1f} s, {len(cues)} subtitles")
