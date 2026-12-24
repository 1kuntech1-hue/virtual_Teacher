from fastapi import FastAPI, HTTPException
from fastapi.middleware.cors import CORSMiddleware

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
