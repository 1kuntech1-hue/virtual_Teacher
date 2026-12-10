import httpx

from app.config import Settings
from app.schemas import ChatRequest, ChatResponse


class ModelUnavailableError(RuntimeError):
    """Local model service is unavailable or returned invalid data."""


class ChatService:
    def __init__(self, settings: Settings) -> None:
        self.settings = settings

    async def answer(self, request: ChatRequest) -> ChatResponse:
        if not self.settings.ollama_enabled:
            return ChatResponse(
                answer=("Demo mode is active. Your question was received. Configure Ollama and set "
                        "OLLAMA_ENABLED=true to receive model-generated teaching responses."),
                mode="demo",
                conversation_id=request.conversation_id,
            )
        prompt = self._build_prompt(request)
        url = f"{self.settings.ollama_base_url.rstrip('/')}/api/chat"
        payload = {"model": self.settings.ollama_model,
                   "messages": [{"role": "user", "content": prompt}], "stream": False}
        try:
            async with httpx.AsyncClient(timeout=self.settings.request_timeout_seconds) as client:
                response = await client.post(url, json=payload)
                response.raise_for_status()
                data = response.json()
        except (httpx.HTTPError, ValueError) as exc:
            raise ModelUnavailableError("Local model service is unavailable or returned invalid data") from exc
        answer = data.get("message", {}).get("content")
        if not isinstance(answer, str) or not answer.strip():
            raise ModelUnavailableError("Local model returned an empty response")
        return ChatResponse(answer=answer.strip(), mode="ollama",
                            conversation_id=request.conversation_id)

    @staticmethod
    def _build_prompt(request: ChatRequest) -> str:
        context = []
        if request.subject:
            context.append(f"Subject: {request.subject}")
        if request.learner_level:
            context.append(f"Learner level: {request.learner_level}")
        return ("You are a patient, accurate virtual teacher. Explain step by step, state uncertainty "
                "honestly, and do not invent citations.\n" + "\n".join(context) +
                f"\nStudent question: {request.message}").strip()
