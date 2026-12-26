from typing import Annotated

import httpx
from fastapi import FastAPI, File, Form, HTTPException, UploadFile
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import JSONResponse, Response

from app.config import get_settings
from app.schemas import (
    AvailableModelsResponse,
    ChapterGenerationRequest,
    ChapterGenerationResponse,
    ChapterReviewRequest,
    ChapterReviewResponse,
    ChatRequest,
    ChatResponse,
    CourseOutlineRequest,
    CourseOutlineResponse,
    CoursePlanRequest,
    CoursePlanResponse,
    PullModelRequest,
    TeachingPlanRequest,
    TeachingPlanResponse,
)
from app.services import ChatService, ModelUnavailableError

settings = get_settings()
app = FastAPI(title="Virtual Teacher AI API", version="0.3.0")
app.add_middleware(
    CORSMiddleware,
    allow_origins=[origin.strip() for origin in settings.cors_allowed_origins.split(",") if origin.strip()],
    allow_credentials=True,
    allow_methods=["GET", "POST"],
    allow_headers=["Content-Type", "Authorization"],
    expose_headers=["Content-Disposition", "X-Avatar-Engine", "X-Render-Seconds"],
)
chat_service = ChatService(settings)


@app.get("/health/live", tags=["health"])
async def live() -> dict[str, str]:
    return {"status": "ok", "service": "ai-api"}


@app.get("/health/ready", tags=["health"])
async def ready() -> dict[str, str | bool]:
    return {
        "status": "ready",
        "ollama_enabled": settings.ollama_enabled,
        "ollama_model": settings.ollama_model,
        "service": "ai-api",
    }


@app.get(
    "/api/v1/models",
    response_model=AvailableModelsResponse,
    response_model_by_alias=True,
    tags=["models"],
)
async def available_models() -> AvailableModelsResponse:
    try:
        return await chat_service.list_models()
    except ModelUnavailableError as exc:
        raise HTTPException(status_code=503, detail=str(exc)) from exc


@app.post("/api/v1/models/pull", tags=["models"])
async def pull_model(request: PullModelRequest) -> dict[str, str]:
    try:
        return await chat_service.pull_model(request.model)
    except ModelUnavailableError as exc:
        raise HTTPException(status_code=503, detail=str(exc)) from exc


@app.post("/api/v1/chat", response_model=ChatResponse, tags=["chat"])
async def chat(request: ChatRequest) -> ChatResponse:
    try:
        return await chat_service.answer(request)
    except ModelUnavailableError as exc:
        raise HTTPException(status_code=503, detail=str(exc)) from exc


@app.post(
    "/api/v1/teaching/prepare",
    response_model=TeachingPlanResponse,
    response_model_by_alias=True,
    tags=["virtual-teacher"],
)
async def prepare_teaching_plan(request: TeachingPlanRequest) -> TeachingPlanResponse:
    try:
        return await chat_service.generate_teaching_plan(request)
    except ModelUnavailableError as exc:
        raise HTTPException(status_code=503, detail=str(exc)) from exc


@app.post(
    "/api/v1/course-plan",
    response_model=CoursePlanResponse,
    response_model_by_alias=True,
    tags=["course-generation"],
)
async def course_plan(request: CoursePlanRequest) -> CoursePlanResponse:
    try:
        return await chat_service.generate_course_plan(request)
    except ModelUnavailableError as exc:
        raise HTTPException(status_code=503, detail=str(exc)) from exc


@app.post(
    "/api/v1/course-chapter",
    response_model=ChapterGenerationResponse,
    response_model_by_alias=True,
    tags=["course-generation"],
)
async def course_chapter(request: ChapterGenerationRequest) -> ChapterGenerationResponse:
    try:
        return await chat_service.generate_chapter(request)
    except ModelUnavailableError as exc:
        raise HTTPException(status_code=503, detail=str(exc)) from exc


@app.post(
    "/api/v1/course-chapter/review",
    response_model=ChapterReviewResponse,
    response_model_by_alias=True,
    tags=["course-generation"],
)
async def course_chapter_review(request: ChapterReviewRequest) -> ChapterReviewResponse:
    try:
        return await chat_service.review_chapter(request)
    except ModelUnavailableError as exc:
        raise HTTPException(status_code=503, detail=str(exc)) from exc


@app.post(
    "/api/v1/course-outline",
    response_model=CourseOutlineResponse,
    response_model_by_alias=True,
    tags=["course-generation"],
)
async def course_outline(request: CourseOutlineRequest) -> CourseOutlineResponse:
    try:
        return await chat_service.generate_course_outline(request)
    except ModelUnavailableError as exc:
        raise HTTPException(status_code=503, detail=str(exc)) from exc


@app.post("/api/v1/avatar/render", status_code=202, tags=["virtual-teacher"])
async def render_avatar_video(
    image: Annotated[UploadFile, File()],
    audio: Annotated[UploadFile, File()],
    prompt: Annotated[str, Form()] = "A professional teacher giving a natural, expressive lesson. Maintain identity, make eye contact, use natural facial expressions, subtle head movement and purposeful explanatory hand and upper-body gestures.",
    resolution: Annotated[str, Form()] = "480p",
    use_int8: Annotated[bool, Form()] = True,
):
    if not settings.avatar_worker_base_url or not settings.avatar_worker_token:
        raise HTTPException(status_code=503, detail="Avatar rendering worker is not configured. Start the LongCat Colab worker and configure AVATAR_WORKER_BASE_URL and AVATAR_WORKER_TOKEN.")
    if resolution not in ("480p", "720p"):
        raise HTTPException(status_code=422, detail="Resolution must be 480p or 720p.")
    image_bytes = await image.read()
    audio_bytes = await audio.read()
    if not image_bytes or len(image_bytes) > 20 * 1024 * 1024:
        raise HTTPException(status_code=413, detail="Teacher image must be non-empty and no larger than 20 MB.")
    if not audio_bytes or len(audio_bytes) > 100 * 1024 * 1024:
        raise HTTPException(status_code=413, detail="Speech audio must be non-empty and no larger than 100 MB.")
    files = {
        "image": (image.filename or "teacher.png", image_bytes, image.content_type or "image/png"),
        "audio": (audio.filename or "speech.wav", audio_bytes, audio.content_type or "audio/wav"),
    }
    data = {"prompt": prompt, "resolution": resolution, "use_int8": str(use_int8).lower()}
    try:
        async with httpx.AsyncClient(timeout=httpx.Timeout(90.0, connect=30.0)) as client:
            response = await client.post(
                settings.avatar_worker_base_url.rstrip("/") + "/v1/render",
                headers={"Authorization": f"Bearer {settings.avatar_worker_token}"},
                files=files,
                data=data,
            )
        if response.status_code >= 400:
            try:
                detail = response.json().get("detail", "Avatar worker failed.")
            except ValueError:
                detail = "Avatar worker failed (HTTP " + str(response.status_code) + ")."
            raise HTTPException(status_code=response.status_code, detail=detail)
        return JSONResponse(content=response.json(), status_code=response.status_code)
    except httpx.TimeoutException as exc:
        raise HTTPException(status_code=504, detail="Could not submit the avatar job to Colab in time.") from exc
    except httpx.HTTPError as exc:
        raise HTTPException(status_code=502, detail="Could not reach the Colab avatar worker. Check its tunnel URL and runtime.") from exc


@app.get("/api/v1/avatar/jobs/{job_id}", tags=["virtual-teacher"])
async def avatar_render_job_status(job_id: str):
    if not settings.avatar_worker_base_url or not settings.avatar_worker_token:
        raise HTTPException(status_code=503, detail="Avatar rendering worker is not configured.")
    try:
        async with httpx.AsyncClient(timeout=30.0) as client:
            response = await client.get(
                settings.avatar_worker_base_url.rstrip("/") + f"/v1/jobs/{job_id}",
                headers={"Authorization": f"Bearer {settings.avatar_worker_token}"},
            )
        if response.status_code >= 400:
            try:
                detail = response.json().get("detail", "Avatar worker job lookup failed.")
            except ValueError:
                detail = "Avatar worker job lookup failed."
            raise HTTPException(status_code=response.status_code, detail=detail)
        return response.json()
    except httpx.HTTPError as exc:
        raise HTTPException(status_code=502, detail="Could not reach the Colab avatar worker.") from exc


@app.get("/api/v1/avatar/jobs/{job_id}/video", tags=["virtual-teacher"])
async def avatar_render_job_video(job_id: str):
    if not settings.avatar_worker_base_url or not settings.avatar_worker_token:
        raise HTTPException(status_code=503, detail="Avatar rendering worker is not configured.")
    try:
        async with httpx.AsyncClient(timeout=httpx.Timeout(600.0, connect=30.0)) as client:
            response = await client.get(
                settings.avatar_worker_base_url.rstrip("/") + f"/v1/jobs/{job_id}/video",
                headers={"Authorization": f"Bearer {settings.avatar_worker_token}"},
            )
        if response.status_code >= 400:
            try:
                detail = response.json().get("detail", "Rendered video is not available.")
            except ValueError:
                detail = "Rendered video is not available."
            raise HTTPException(status_code=response.status_code, detail=detail)
        return Response(
            content=response.content,
            media_type="video/mp4",
            headers={"Content-Disposition": response.headers.get("content-disposition", 'attachment; filename="virtual-teacher.mp4"')},
        )
    except httpx.TimeoutException as exc:
        raise HTTPException(status_code=504, detail="Timed out while downloading the rendered video.") from exc
    except httpx.HTTPError as exc:
        raise HTTPException(status_code=502, detail="Could not download the rendered video from Colab.") from exc

# InfiniteTalk is an independent provider. It has a different Wan-based inference
# pipeline and must not be routed through the LongCat worker.
@app.get("/api/v1/avatar/infinitetalk/health", tags=["virtual-teacher"])
async def infinitetalk_worker_health():
    if not settings.infinitetalk_worker_base_url or not settings.infinitetalk_worker_token:
        return {
            "status": "not_configured",
            "detail": "Start the InfiniteTalk Colab notebook and configure INFINITETALK_WORKER_BASE_URL and INFINITETALK_WORKER_TOKEN.",
        }
    try:
        async with httpx.AsyncClient(timeout=20.0) as client:
            response = await client.get(
                settings.infinitetalk_worker_base_url.rstrip("/") + "/health",
                headers={"Authorization": f"Bearer {settings.infinitetalk_worker_token}"},
            )
        if response.status_code >= 400:
            raise HTTPException(status_code=response.status_code, detail="InfiniteTalk worker health check failed.")
        return response.json()
    except httpx.HTTPError as exc:
        raise HTTPException(status_code=502, detail="Could not reach the InfiniteTalk Colab worker. Check its tunnel URL and runtime.") from exc


@app.post("/api/v1/avatar/infinitetalk/render", status_code=202, tags=["virtual-teacher"])
async def render_infinitetalk_avatar(
    image: Annotated[UploadFile, File()],
    audio: Annotated[UploadFile, File()],
    prompt: Annotated[str, Form()] = "A realistic professional teacher delivering an educational lesson. Preserve the teacher identity from the reference portrait. Use natural eye contact, accurate lip synchronization, subtle facial expressions, coordinated head movement and restrained explanatory upper-body motion.",
    resolution: Annotated[str, Form()] = "480p",
):
    if not settings.infinitetalk_worker_base_url or not settings.infinitetalk_worker_token:
        raise HTTPException(status_code=503, detail="InfiniteTalk Colab worker is not configured. Start the InfiniteTalk notebook and set INFINITETALK_WORKER_BASE_URL and INFINITETALK_WORKER_TOKEN.")
    if resolution not in ("480p", "720p"):
        raise HTTPException(status_code=422, detail="Resolution must be 480p or 720p.")
    image_bytes = await image.read()
    audio_bytes = await audio.read()
    if not image_bytes or len(image_bytes) > 20 * 1024 * 1024:
        raise HTTPException(status_code=413, detail="Teacher image must be non-empty and no larger than 20 MB.")
    if not audio_bytes or len(audio_bytes) > 100 * 1024 * 1024:
        raise HTTPException(status_code=413, detail="Speech audio must be non-empty and no larger than 100 MB.")
    files = {
        "image": (image.filename or "teacher.png", image_bytes, image.content_type or "image/png"),
        "audio": (audio.filename or "speech.wav", audio_bytes, audio.content_type or "audio/wav"),
    }
    data = {"prompt": prompt, "resolution": resolution}
    try:
        async with httpx.AsyncClient(timeout=httpx.Timeout(90.0, connect=30.0)) as client:
            response = await client.post(
                settings.infinitetalk_worker_base_url.rstrip("/") + "/v1/render",
                headers={"Authorization": f"Bearer {settings.infinitetalk_worker_token}"},
                files=files,
                data=data,
            )
        if response.status_code >= 400:
            try:
                detail = response.json().get("detail", "InfiniteTalk render submission failed.")
            except ValueError:
                detail = "InfiniteTalk render submission failed (HTTP " + str(response.status_code) + ")."
            raise HTTPException(status_code=response.status_code, detail=detail)
        return JSONResponse(content=response.json(), status_code=response.status_code)
    except httpx.TimeoutException as exc:
        raise HTTPException(status_code=504, detail="Could not submit the InfiniteTalk job to Colab in time.") from exc
    except httpx.HTTPError as exc:
        raise HTTPException(status_code=502, detail="Could not reach the InfiniteTalk Colab worker. Check its tunnel URL and runtime.") from exc


@app.get("/api/v1/avatar/infinitetalk/jobs/{job_id}", tags=["virtual-teacher"])
async def infinitetalk_render_job_status(job_id: str):
    if not settings.infinitetalk_worker_base_url or not settings.infinitetalk_worker_token:
        raise HTTPException(status_code=503, detail="InfiniteTalk Colab worker is not configured.")
    try:
        async with httpx.AsyncClient(timeout=30.0) as client:
            response = await client.get(
                settings.infinitetalk_worker_base_url.rstrip("/") + f"/v1/jobs/{job_id}",
                headers={"Authorization": f"Bearer {settings.infinitetalk_worker_token}"},
            )
        if response.status_code >= 400:
            try:
                detail = response.json().get("detail", "InfiniteTalk job lookup failed.")
            except ValueError:
                detail = "InfiniteTalk job lookup failed."
            raise HTTPException(status_code=response.status_code, detail=detail)
        return response.json()
    except httpx.HTTPError as exc:
        raise HTTPException(status_code=502, detail="Could not reach the InfiniteTalk Colab worker.") from exc


@app.get("/api/v1/avatar/infinitetalk/jobs/{job_id}/video", tags=["virtual-teacher"])
async def infinitetalk_render_job_video(job_id: str):
    if not settings.infinitetalk_worker_base_url or not settings.infinitetalk_worker_token:
        raise HTTPException(status_code=503, detail="InfiniteTalk Colab worker is not configured.")
    try:
        async with httpx.AsyncClient(timeout=httpx.Timeout(600.0, connect=30.0)) as client:
            response = await client.get(
                settings.infinitetalk_worker_base_url.rstrip("/") + f"/v1/jobs/{job_id}/video",
                headers={"Authorization": f"Bearer {settings.infinitetalk_worker_token}"},
            )
        if response.status_code >= 400:
            try:
                detail = response.json().get("detail", "InfiniteTalk rendered video is not available.")
            except ValueError:
                detail = "InfiniteTalk rendered video is not available."
            raise HTTPException(status_code=response.status_code, detail=detail)
        return Response(
            content=response.content,
            media_type="video/mp4",
            headers={"Content-Disposition": response.headers.get("content-disposition", 'attachment; filename="virtual-teacher-infinitetalk.mp4"')},
        )
    except httpx.TimeoutException as exc:
        raise HTTPException(status_code=504, detail="Timed out while downloading the InfiniteTalk video.") from exc
    except httpx.HTTPError as exc:
        raise HTTPException(status_code=502, detail="Could not download the InfiniteTalk video from Colab.") from exc

