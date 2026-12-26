from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import uuid
from pathlib import Path
from typing import Any

from fastapi import BackgroundTasks, FastAPI, File, Form, Header, HTTPException, UploadFile
from fastapi.responses import FileResponse
import torch

ROOT = Path(os.environ.get("INFINITETALK_REPO", "/content/InfiniteTalk")).resolve()
WEIGHTS = Path(os.environ.get("INFINITETALK_WEIGHTS", "/content/weights")).resolve()
WAN_CHECKPOINT = Path(os.environ.get("WAN_CHECKPOINT", str(WEIGHTS / "Wan2.1-I2V-14B-480P"))).resolve()
INFINITETALK_CHECKPOINT = Path(os.environ.get("INFINITETALK_CHECKPOINT", str(WEIGHTS / "InfiniteTalk/single/infinitetalk.safetensors"))).resolve()
INFINITETALK_QUANT = Path(os.environ.get("INFINITETALK_QUANT", str(WEIGHTS / "InfiniteTalk/quant_models/infinitetalk_single_int8.safetensors"))).resolve()
WAV2VEC_CHECKPOINT = Path(os.environ.get("WAV2VEC_CHECKPOINT", str(WEIGHTS / "chinese-wav2vec2-base"))).resolve()
TOKEN = os.environ.get("AVATAR_WORKER_TOKEN", "")
MAX_IMAGE_BYTES = 20 * 1024 * 1024
MAX_AUDIO_BYTES = 100 * 1024 * 1024
MAX_AUDIO_SECONDS = 120
MAX_FRAME_NUM = 3000
JOBS: dict[str, dict[str, Any]] = {}
app = FastAPI(title="Virtual Teacher InfiniteTalk Worker", version="0.1.0")


def check_token(value: str | None) -> None:
    if not TOKEN or value != f"Bearer {TOKEN}":
        raise HTTPException(status_code=401, detail="Invalid InfiniteTalk worker token.")


def model_files_ready() -> bool:
    return (
        (ROOT / "generate_infinitetalk.py").is_file()
        and WAN_CHECKPOINT.is_dir()
        and (WAN_CHECKPOINT / "diffusion_pytorch_model.safetensors.index.json").is_file()
        and INFINITETALK_CHECKPOINT.is_file()
        and INFINITETALK_QUANT.is_file()
        and INFINITETALK_QUANT.with_suffix(".json").is_file()
        and WAV2VEC_CHECKPOINT.is_dir()
        and (WAV2VEC_CHECKPOINT / "config.json").is_file()
    )


@app.get("/health")
async def health(authorization: str | None = Header(default=None)):
    check_token(authorization)
    gpu_count = torch.cuda.device_count() if torch.cuda.is_available() else 0
    gpu_memory_gb = [
        round(torch.cuda.get_device_properties(i).total_memory / (1024 ** 3), 1)
        for i in range(gpu_count)
    ]
    free_disk_gb = round(shutil.disk_usage("/content").free / (1024 ** 3), 1)
    ready = model_files_ready()
    return {
        "status": "ready" if ready and gpu_count > 0 else "not_ready",
        "engine": "infinitetalk",
        "gpu_available": gpu_count > 0,
        "gpu_count": gpu_count,
        "gpu_memory_gb": gpu_memory_gb,
        "low_vram_mode": True,
        "model_files_ready": ready,
        "free_disk_gb": free_disk_gb,
        "warning": (
            "This Wan 2.1 14B pipeline is memory-intensive. INT8 quantization and CPU offload are enabled, "
            "but a T4-class GPU can still run out of VRAM. A failed preflight or CUDA OOM is not an application error."
            if gpu_memory_gb and max(gpu_memory_gb) < 24 else ""
        ),
    }


def run_render_job(
    job_id: str,
    work: Path,
    input_json: Path,
    output_prefix: Path,
    resolution: str,
) -> None:
    job = JOBS[job_id]
    job["status"] = "running"
    job["started_at"] = time.time()
    try:
        audio_path = Path(json.loads(input_json.read_text(encoding="utf-8"))["cond_audio"]["person1"])
        probe = subprocess.run(
            [
                "ffprobe", "-v", "error", "-show_entries", "format=duration",
                "-of", "default=noprint_wrappers=1:nokey=1", str(audio_path),
            ],
            capture_output=True,
            text=True,
            timeout=30,
            check=True,
        )
        duration = float(probe.stdout.strip())
        if duration <= 0 or duration > MAX_AUDIO_SECONDS:
            raise ValueError(f"Audio must be between 0 and {MAX_AUDIO_SECONDS} seconds for this preview worker.")

        if not torch.cuda.is_available():
            raise RuntimeError("No CUDA GPU is available in this Colab runtime.")
        if not model_files_ready():
            raise RuntimeError("InfiniteTalk model files are incomplete. Rerun the notebook model-download cell.")

        output_prefix.parent.mkdir(parents=True, exist_ok=True)
        model_size = "infinitetalk-480" if resolution == "480p" else "infinitetalk-720"
        command = [
            sys.executable, "generate_infinitetalk.py",
            "--task", "infinitetalk-14B",
            "--ckpt_dir", str(WAN_CHECKPOINT),
            "--wav2vec_dir", str(WAV2VEC_CHECKPOINT),
            "--infinitetalk_dir", str(INFINITETALK_CHECKPOINT),
            "--input_json", str(input_json),
            "--size", model_size,
            "--sample_steps", "40",
            "--num_persistent_param_in_dit", "0",
            "--t5_cpu",
            "--mode", "streaming",
            "--motion_frame", "9",
            "--max_frame_num", str(MAX_FRAME_NUM),
            "--quant", "int8",
            "--quant_dir", str(INFINITETALK_QUANT),
            "--save_file", str(output_prefix),
        ]
        log_path = work / "render.log"
        with log_path.open("w", encoding="utf-8") as log:
            completed = subprocess.run(
                command,
                cwd=ROOT,
                stdout=log,
                stderr=subprocess.STDOUT,
                timeout=60 * 60 * 3,
                check=False,
            )
        if completed.returncode != 0:
            tail = log_path.read_text(encoding="utf-8", errors="replace")[-7000:]
            raise RuntimeError("InfiniteTalk render failed: " + tail)

        result = Path(str(output_prefix) + ".mp4")
        if not result.is_file():
            candidates = list(output_prefix.parent.glob("*.mp4"))
            if not candidates:
                raise RuntimeError("InfiniteTalk finished without producing an MP4 file.")
            result = max(candidates, key=lambda item: item.stat().st_mtime)

        job.update({
            "status": "completed",
            "video_path": str(result),
            "render_seconds": round(time.time() - job["started_at"], 2),
            "audio_seconds": round(duration, 2),
            "completed_at": time.time(),
        })
    except Exception as exc:
        job.update({"status": "failed", "error": str(exc)[:7000], "completed_at": time.time()})
    finally:
        job["work_dir"] = str(work)


@app.post("/v1/render", status_code=202)
async def render_avatar(
    background_tasks: BackgroundTasks,
    image: UploadFile = File(...),
    audio: UploadFile = File(...),
    authorization: str | None = Header(default=None),
    prompt: str = Form(default="A realistic professional teacher delivering an educational lesson. Preserve identity from the reference portrait. Accurate lip synchronization, natural eye contact, subtle facial expressions, coordinated head movement and restrained explanatory upper-body motion. Avoid exaggerated or repetitive gestures."),
    resolution: str = Form(default="480p"),
):
    check_token(authorization)
    if resolution not in ("480p", "720p"):
        raise HTTPException(status_code=422, detail="Resolution must be 480p or 720p.")
    if not torch.cuda.is_available():
        raise HTTPException(status_code=503, detail="No CUDA GPU is available. Select a GPU runtime in Colab.")
    if not model_files_ready():
        raise HTTPException(status_code=503, detail="InfiniteTalk model files are not ready. Run all model-download cells in the Colab notebook.")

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
    work = Path(tempfile.mkdtemp(prefix=f"vt-infinitetalk-{job_id}-", dir="/content"))
    input_dir, output_dir = work / "input", work / "output"
    input_dir.mkdir()
    output_dir.mkdir()
    image_path = input_dir / f"teacher{image_ext}"
    audio_path = input_dir / f"speech{audio_ext}"
    image_path.write_bytes(image_bytes)
    audio_path.write_bytes(audio_bytes)

    # InfiniteTalk's official image-to-video example stores the still image in cond_video.
    input_json = input_dir / "request.json"
    input_json.write_text(
        json.dumps({
            "prompt": prompt[:1750],
            "cond_video": str(image_path),
            "cond_audio": {"person1": str(audio_path)},
        }),
        encoding="utf-8",
    )
    output_prefix = output_dir / "virtual-teacher"
    JOBS[job_id] = {
        "job_id": job_id,
        "engine": "infinitetalk",
        "status": "queued",
        "created_at": time.time(),
        "resolution": resolution,
    }
    background_tasks.add_task(run_render_job, job_id, work, input_json, output_prefix, resolution)
    return {"jobId": job_id, "engine": "infinitetalk", "status": "queued"}


@app.get("/v1/jobs/{job_id}")
async def get_job(job_id: str, authorization: str | None = Header(default=None)):
    check_token(authorization)
    job = JOBS.get(job_id)
    if not job:
        raise HTTPException(status_code=404, detail="InfiniteTalk job not found in this Colab session.")
    return {key: value for key, value in job.items() if key not in ("video_path", "work_dir")}


@app.get("/v1/jobs/{job_id}/video")
async def get_job_video(job_id: str, authorization: str | None = Header(default=None)):
    check_token(authorization)
    job = JOBS.get(job_id)
    if not job:
        raise HTTPException(status_code=404, detail="InfiniteTalk job not found.")
    if job.get("status") != "completed" or not job.get("video_path"):
        raise HTTPException(status_code=409, detail="InfiniteTalk job is not complete.")
    video = Path(job["video_path"])
    if not video.is_file():
        raise HTTPException(status_code=410, detail="Rendered InfiniteTalk video is no longer available.")
    return FileResponse(video, media_type="video/mp4", filename=f"virtual-teacher-infinitetalk-{job_id}.mp4")
