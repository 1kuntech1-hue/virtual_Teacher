from __future__ import annotations

import json
import os
import shutil
import subprocess
import tempfile
import time
import uuid
from pathlib import Path

from fastapi import FastAPI, File, Form, Header, HTTPException, UploadFile
from fastapi.responses import FileResponse
from pydantic import BaseModel, Field

ROOT = Path(os.environ.get("LONGCAT_REPO", "/content/LongCat-Video")).resolve()
CHECKPOINT = Path(os.environ.get("LONGCAT_CHECKPOINT", "/content/weights/LongCat-Video-Avatar-1.6")).resolve()
BASE_WEIGHTS = Path(os.environ.get("LONGCAT_BASE_WEIGHTS", "/content/weights/LongCat-Video")).resolve()
TOKEN = os.environ.get("AVATAR_WORKER_TOKEN", "")
MAX_IMAGE_BYTES = 20 * 1024 * 1024
MAX_AUDIO_BYTES = 100 * 1024 * 1024
app = FastAPI(title="Virtual Teacher LongCat Avatar Worker", version="0.1.0")


class RenderOptions(BaseModel):
    prompt: str = Field(default="A professional teacher giving a natural, expressive lesson. Maintain the person's identity, make eye contact with the learner, use natural facial expressions, subtle head movement and purposeful explanatory hand and upper-body gestures. Avoid repetitive or exaggerated motion.", max_length=1800)
    resolution: str = Field(default="480p", pattern="^(480p|720p)$")
    use_int8: bool = True


def check_token(value: str | None) -> None:
    if not TOKEN or not value or value != f"Bearer {TOKEN}":
        raise HTTPException(status_code=401, detail="Invalid avatar worker token.")


@app.get("/health")
async def health():
    import torch
    return {
        "status": "ready" if torch.cuda.is_available() and ROOT.exists() and CHECKPOINT.exists() and BASE_WEIGHTS.exists() else "not_ready",
        "gpu_available": torch.cuda.is_available(),
        "gpu_count": torch.cuda.device_count(),
        "gpu_names": [torch.cuda.get_device_name(i) for i in range(torch.cuda.device_count())] if torch.cuda.is_available() else [],
        "repo_ready": ROOT.exists(),
        "avatar_checkpoint_ready": CHECKPOINT.exists(),
        "base_checkpoint_ready": BASE_WEIGHTS.exists(),
    }


@app.post("/v1/render")
async def render_avatar(
    image: UploadFile = File(...),
    audio: UploadFile = File(...),
    authorization: str | None = Header(default=None),
    prompt: str = Form(default="A professional teacher giving a natural, expressive lesson. Maintain the person's identity, make eye contact with the learner, use natural facial expressions, subtle head movement and purposeful explanatory hand and upper-body gestures. Avoid repetitive or exaggerated motion."),
    resolution: str = Form(default="480p"),
    use_int8: bool = Form(default=True),
):
    check_token(authorization)
    if not TOKEN:
        raise HTTPException(status_code=503, detail="Worker token is not configured.")
    if resolution not in ("480p", "720p"):
        raise HTTPException(status_code=422, detail="Resolution must be 480p or 720p.")
    if not (ROOT / "run_demo_avatar_single_audio_to_video.py").is_file():
        raise HTTPException(status_code=503, detail="LongCat source repository is missing.")
    if not (CHECKPOINT / "loraB" / "lora.safetensors").is_file() or not (BASE_WEIGHTS / "text_encoder").exists():
        raise HTTPException(status_code=503, detail="LongCat model weights are not fully installed.")
    import torch
    gpu_count = torch.cuda.device_count() if torch.cuda.is_available() else 0
    gpu_memory_gb = [torch.cuda.get_device_properties(i).total_memory / (1024 ** 3) for i in range(gpu_count)]
    if gpu_count >= 2:
        process_count = 2
        context_size = 2
    elif gpu_count == 1 and gpu_memory_gb[0] >= 78:
        process_count = 1
        context_size = 1
    else:
        raise HTTPException(status_code=503, detail="LongCat Avatar 1.6 needs either two CUDA GPUs or one GPU with approximately 80 GB VRAM for this worker configuration. Current GPU(s): " + str(gpu_memory_gb) + " GB.")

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
    input_dir = work / "input"
    output_dir = work / "output"
    input_dir.mkdir()
    output_dir.mkdir()
    image_path = input_dir / f"teacher{image_ext}"
    audio_path = input_dir / f"speech{audio_ext}"
    image_path.write_bytes(image_bytes)
    audio_path.write_bytes(audio_bytes)
    input_json = input_dir / "request.json"
    input_json.write_text(json.dumps({
        "prompt": prompt,
        "cond_image": str(image_path),
        "cond_audio": {"person1": str(audio_path)},
    }), encoding="utf-8")

    command = [
        "torchrun", f"--nproc_per_node={process_count}", "run_demo_avatar_single_audio_to_video.py",
        f"--context_parallel_size={context_size}",
        f"--checkpoint_dir={CHECKPOINT}",
        "--stage_1=ai2v",
        f"--input_json={input_json}",
        f"--output_dir={output_dir}",
        f"--resolution={resolution}",
        "--use_distill",
        "--lora_path", "loraB/lora.safetensors",
        "--model_type", "avatar-v1.6",
        "--mix_steps=4",
        "--mix_alpha=1.0",
    ]
    if use_int8:
        command.append("--use_int8")

    log_path = work / "render.log"
    started = time.monotonic()
    try:
        with log_path.open("w", encoding="utf-8") as log:
            completed = subprocess.run(command, cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, timeout=60 * 60 * 2, check=False)
        if completed.returncode != 0:
            tail = log_path.read_text(encoding="utf-8", errors="replace")[-5000:]
            raise HTTPException(status_code=500, detail="LongCat render failed. Worker log tail: " + tail)
        videos = list(output_dir.glob("*.mp4"))
        if not videos:
            raise HTTPException(status_code=500, detail="LongCat finished without producing an MP4 file.")
        result = max(videos, key=lambda item: item.stat().st_mtime)
        headers = {
            "Content-Disposition": f'attachment; filename="virtual-teacher-{job_id}.mp4"',
            "X-Avatar-Engine": "longcat-avatar-1.6",
            "X-Render-Seconds": str(round(time.monotonic() - started, 2)),
        }
        return FileResponse(result, media_type="video/mp4", headers=headers, filename=f"virtual-teacher-{job_id}.mp4")
    except subprocess.TimeoutExpired as exc:
        raise HTTPException(status_code=504, detail="LongCat render exceeded the two-hour worker limit.") from exc
    finally:
        # FileResponse streams after the endpoint returns; retain successful output.
        # A later cleanup task can remove completed jobs after download retention is implemented.
        pass
