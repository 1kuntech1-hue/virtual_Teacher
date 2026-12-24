from __future__ import annotations

import json
import math
import os
import subprocess
import tempfile
import time
import uuid
from pathlib import Path
from typing import Any

from fastapi import BackgroundTasks, FastAPI, File, Form, Header, HTTPException, UploadFile
from fastapi.responses import FileResponse
import torch

ROOT = Path(os.environ.get("LONGCAT_REPO", "/content/LongCat-Video")).resolve()
CHECKPOINT = Path(os.environ.get("LONGCAT_CHECKPOINT", "/content/weights/LongCat-Video-Avatar-1.6")).resolve()
BASE_WEIGHTS = Path(os.environ.get("LONGCAT_BASE_WEIGHTS", "/content/weights/LongCat-Video")).resolve()
TOKEN = os.environ.get("AVATAR_WORKER_TOKEN", "")
MAX_IMAGE_BYTES = 20 * 1024 * 1024
MAX_AUDIO_BYTES = 100 * 1024 * 1024
MAX_AUDIO_SECONDS = 600
JOBS: dict[str, dict[str, Any]] = {}
app = FastAPI(title="Virtual Teacher LongCat Avatar Worker", version="0.2.0")


def check_token(value: str | None) -> None:
    if not TOKEN or value != f"Bearer {TOKEN}":
        raise HTTPException(status_code=401, detail="Invalid avatar worker token.")


@app.get("/health")
async def health():
    gpu_count = torch.cuda.device_count() if torch.cuda.is_available() else 0
    gpu_memory_gb = [round(torch.cuda.get_device_properties(i).total_memory / (1024 ** 3), 1) for i in range(gpu_count)]
    hardware_ok = sum(gpu_memory_gb) >= 78 and (gpu_count >= 2 or (gpu_count == 1 and gpu_memory_gb[0] >= 78))
    files_ok = ROOT.exists() and (ROOT / "run_demo_avatar_single_audio_to_video.py").is_file()
    files_ok = files_ok and (CHECKPOINT / "loraB" / "lora.safetensors").is_file() and (BASE_WEIGHTS / "text_encoder").exists()
    return {
        "status": "ready" if hardware_ok and files_ok else "not_ready",
        "gpu_available": torch.cuda.is_available(),
        "gpu_count": gpu_count,
        "gpu_memory_gb": gpu_memory_gb,
        "repo_ready": ROOT.exists(),
        "avatar_checkpoint_ready": CHECKPOINT.exists(),
        "base_checkpoint_ready": BASE_WEIGHTS.exists(),
        "hardware_compatible": hardware_ok,
    }


def run_render_job(job_id: str, work: Path, input_json: Path, output_dir: Path, resolution: str, use_int8: bool) -> None:
    job = JOBS[job_id]
    job["status"] = "running"
    job["started_at"] = time.time()
    try:
        audio_path = Path(json.loads(input_json.read_text(encoding="utf-8"))["cond_audio"]["person1"])
        probe = subprocess.run(
            ["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", str(audio_path)],
            capture_output=True, text=True, timeout=30, check=True,
        )
        duration = float(probe.stdout.strip())
        if duration <= 0 or duration > MAX_AUDIO_SECONDS:
            raise ValueError(f"Audio duration must be between 0 and {MAX_AUDIO_SECONDS} seconds.")
        # Avatar 1.6 creates 93 frames for the first ~3.72s and appends 80 frames (~3.2s) per segment.
        num_segments = max(1, math.ceil(max(0.0, duration - 3.72) / 3.2) + 1)
        gpu_count = torch.cuda.device_count() if torch.cuda.is_available() else 0
        gpu_memory_gb = [torch.cuda.get_device_properties(i).total_memory / (1024 ** 3) for i in range(gpu_count)]
        if gpu_count >= 2 and sum(gpu_memory_gb) >= 78:
            process_count, context_size = 2, 2
        elif gpu_count == 1 and gpu_memory_gb[0] >= 78:
            process_count, context_size = 1, 1
        else:
            raise RuntimeError(f"Unsupported GPU allocation: {gpu_memory_gb} GB VRAM. Need two GPUs or one approximately 80 GB GPU.")
        command = [
            "torchrun", f"--nproc_per_node={process_count}", "run_demo_avatar_single_audio_to_video.py",
            f"--context_parallel_size={context_size}",
            f"--checkpoint_dir={CHECKPOINT}",
            "--stage_1=ai2v",
            f"--input_json={input_json}",
            f"--output_dir={output_dir}",
            f"--resolution={resolution}",
            f"--num_segments={num_segments}",
            "--use_distill",
            "--lora_path", "loraB/lora.safetensors",
            "--model_type", "avatar-v1.6",
            "--mix_steps=4",
            "--mix_alpha=1.0",
        ]
        if use_int8:
            command.append("--use_int8")
        log_path = work / "render.log"
        with log_path.open("w", encoding="utf-8") as log:
            completed = subprocess.run(command, cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, timeout=60 * 60 * 2, check=False)
        if completed.returncode != 0:
            tail = log_path.read_text(encoding="utf-8", errors="replace")[-5000:]
            raise RuntimeError("LongCat render failed: " + tail)
        videos = list(output_dir.glob("*.mp4"))
        if not videos:
            raise RuntimeError("LongCat finished without producing an MP4 file.")
        result = max(videos, key=lambda item: item.stat().st_mtime)
        job.update({"status": "completed", "video_path": str(result), "render_seconds": round(time.time() - job["started_at"], 2), "audio_seconds": round(duration, 2), "completed_at": time.time()})
    except Exception as exc:
        job.update({"status": "failed", "error": str(exc)[:6000], "completed_at": time.time()})
    finally:
        job["work_dir"] = str(work)


@app.post("/v1/render", status_code=202)
async def render_avatar(
    background_tasks: BackgroundTasks,
    image: UploadFile = File(...),
    audio: UploadFile = File(...),
    authorization: str | None = Header(default=None),
    prompt: str = Form(default="A professional teacher giving a natural, expressive lesson. Maintain the person's identity, make eye contact with the learner, use natural facial expressions, subtle head movement and purposeful explanatory hand and upper-body gestures. Avoid repetitive or exaggerated motion."),
    resolution: str = Form(default="480p"),
    use_int8: bool = Form(default=True),
):
    check_token(authorization)
    if resolution not in ("480p", "720p"):
        raise HTTPException(status_code=422, detail="Resolution must be 480p or 720p.")
    if not (ROOT / "run_demo_avatar_single_audio_to_video.py").is_file():
        raise HTTPException(status_code=503, detail="LongCat source repository is missing.")
    if not (CHECKPOINT / "loraB" / "lora.safetensors").is_file() or not (BASE_WEIGHTS / "text_encoder").exists():
        raise HTTPException(status_code=503, detail="LongCat model weights are not fully installed.")
    gpu_count = torch.cuda.device_count() if torch.cuda.is_available() else 0
    gpu_memory_gb = [torch.cuda.get_device_properties(i).total_memory / (1024 ** 3) for i in range(gpu_count)]
    if not (sum(gpu_memory_gb) >= 78 and (gpu_count >= 2 or (gpu_count == 1 and gpu_memory_gb[0] >= 78))):
        raise HTTPException(status_code=503, detail=f"Unsupported GPU allocation: {gpu_memory_gb} GB VRAM. Need at least approximately 78 GB total VRAM across two GPUs, or one approximately 80 GB GPU.")
    image_ext = Path(image.filename or "teacher.png").suffix.lower()
    audio_ext = Path(audio.filename or "speech.wav").suffix.lower()
    if image_ext not in (".png", ".jpg", ".jpeg", ".webp"):
        raise HTTPException(status_code=415, detail="Teacher image must be PNG, JPG or WEBP.")
    if audio_ext not in (".wav", ".mp3", ".flac", ".m4a"):
        raise HTTPException(status_code=415, detail="Speech audio must be WAV, MP3, FLAC or M4A.")
    image_bytes = await image.read()
    audio_bytes = await audio.read()
    if not image_bytes or len(image_bytes) > MAX_IMAGE_BYTES:
        raise HTTPException(status_code=413, detail="Teacher image is empty or exceeds 20 MB.")
    if not audio_bytes or len(audio_bytes) > MAX_AUDIO_BYTES:
        raise HTTPException(status_code=413, detail="Speech audio is empty or exceeds 100 MB.")
    job_id = uuid.uuid4().hex
    work = Path(tempfile.mkdtemp(prefix=f"vt-avatar-{job_id}-", dir="/content"))
    input_dir, output_dir = work / "input", work / "output"
    input_dir.mkdir()
    output_dir.mkdir()
    image_path, audio_path = input_dir / f"teacher{image_ext}", input_dir / f"speech{audio_ext}"
    image_path.write_bytes(image_bytes)
    audio_path.write_bytes(audio_bytes)
    input_json = input_dir / "request.json"
    input_json.write_text(json.dumps({"prompt": prompt, "cond_image": str(image_path), "cond_audio": {"person1": str(audio_path)}}), encoding="utf-8")
    JOBS[job_id] = {"job_id": job_id, "engine": "longcat-avatar-1.6", "status": "queued", "created_at": time.time()}
    background_tasks.add_task(run_render_job, job_id, work, input_json, output_dir, resolution, use_int8)
    return {"jobId": job_id, "engine": "longcat-avatar-1.6", "status": "queued"}


@app.get("/v1/jobs/{job_id}")
async def get_job(job_id: str, authorization: str | None = Header(default=None)):
    check_token(authorization)
    job = JOBS.get(job_id)
    if not job:
        raise HTTPException(status_code=404, detail="Avatar render job not found in this Colab session.")
    return {key: value for key, value in job.items() if key not in ("video_path", "work_dir")}


@app.get("/v1/jobs/{job_id}/video")
async def get_job_video(job_id: str, authorization: str | None = Header(default=None)):
    check_token(authorization)
    job = JOBS.get(job_id)
    if not job:
        raise HTTPException(status_code=404, detail="Avatar render job not found.")
    if job.get("status") != "completed" or not job.get("video_path"):
        raise HTTPException(status_code=409, detail="Avatar render job is not complete.")
    video = Path(job["video_path"])
    if not video.is_file():
        raise HTTPException(status_code=410, detail="Rendered video is no longer available.")
    return FileResponse(video, media_type="video/mp4", filename=f"virtual-teacher-{job_id}.mp4")
