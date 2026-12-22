from fastapi import FastAPI, HTTPException
from fastapi.middleware.cors import CORSMiddleware

from app.config import get_settings
from app.schemas import ChatRequest, ChatResponse, CourseOutlineRequest, CourseOutlineResponse
from app.services import ChatService, ModelUnavailableError

settings = get_settings()
app = FastAPI(title="Virtual Teacher AI API", version="0.2.0")
app.add_middleware(CORSMiddleware, allow_origins=["http://localhost:3000"],
                   allow_credentials=True, allow_methods=["GET", "POST"],
                   allow_headers=["Content-Type", "Authorization"])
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


@app.post("/api/v1/chat", response_model=ChatResponse, tags=["chat"])
async def chat(request: ChatRequest) -> ChatResponse:
    try:
        return await chat_service.answer(request)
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
