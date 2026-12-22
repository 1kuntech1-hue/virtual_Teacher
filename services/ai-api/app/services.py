import json

import httpx

from app.config import Settings
from app.schemas import (
    ChatRequest,
    ChatResponse,
    CourseOutlineRequest,
    CourseOutlineResponse,
)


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
        data = await self._ollama_chat(
            [{"role": "user", "content": prompt}], timeout=self.settings.request_timeout_seconds
        )
        answer = data.get("message", {}).get("content")
        if not isinstance(answer, str) or not answer.strip():
            raise ModelUnavailableError("Local model returned an empty response")
        return ChatResponse(answer=answer.strip(), mode="ollama",
                            conversation_id=request.conversation_id)

    async def generate_course_outline(self, request: CourseOutlineRequest) -> CourseOutlineResponse:
        if not self.settings.ollama_enabled:
            raise ModelUnavailableError(
                "Ollama is disabled. Set OLLAMA_ENABLED=true in the AI API environment."
            )

        prompt = self._course_outline_prompt(request)
        data = await self._ollama_chat(
            [{"role": "system", "content": (
                "You are an experienced curriculum designer and teacher. "
                "Return only valid JSON matching the requested structure. "
                "Do not include markdown fences or commentary."
            )}, {"role": "user", "content": prompt}],
            timeout=max(self.settings.request_timeout_seconds, 180.0),
            json_mode=True,
        )
        raw = data.get("message", {}).get("content")
        if not isinstance(raw, str) or not raw.strip():
            raise ModelUnavailableError("Ollama returned an empty course outline")
        try:
            parsed = json.loads(raw)
            outline = CourseOutlineResponse.model_validate(parsed)
        except (json.JSONDecodeError, ValueError) as exc:
            raise ModelUnavailableError(
                "Ollama returned an outline that did not match the required course structure. "
                "Try again or use the offline template."
            ) from exc
        if not outline.chapters:
            raise ModelUnavailableError("Ollama returned no course chapters")
        return outline

    async def _ollama_chat(
        self, messages: list[dict[str, str]], timeout: float, json_mode: bool = False
    ) -> dict:
        url = f"{self.settings.ollama_base_url.rstrip('/')}/api/chat"
        payload = {
            "model": self.settings.ollama_model,
            "messages": messages,
            "stream": False,
        }
        if json_mode:
            payload["format"] = "json"
            payload["options"] = {"temperature": 0.2}
        try:
            async with httpx.AsyncClient(timeout=timeout) as client:
                response = await client.post(url, json=payload)
                response.raise_for_status()
                data = response.json()
        except (httpx.HTTPError, ValueError) as exc:
            raise ModelUnavailableError(
                "Could not reach Ollama. Start Ollama, pull the configured model, "
                "and check OLLAMA_BASE_URL."
            ) from exc
        if not isinstance(data, dict):
            raise ModelUnavailableError("Ollama returned an invalid response")
        return data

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

    @staticmethod
    def _course_outline_prompt(request: CourseOutlineRequest) -> str:
        return f"""
Create a complete, teachable first-draft course outline using the teacher's syllabus.

Course title: {request.course_title}
Subject: {request.subject or "Infer from the syllabus"}
Target audience: {request.target_audience or "General learners"}
Teaching language: {request.teaching_language}

Syllabus/material:
{request.syllabus_text}

Return one JSON object with this exact structure:
{{
  "provider": "ollama",
  "isAiGenerated": true,
  "requiresTeacherReview": true,
  "chapters": [
    {{
      "title": "Chapter title",
      "description": "What this chapter teaches",
      "sequence": 1,
      "lessons": [
        {{
          "title": "Lesson title",
          "description": "Short learning outcome",
          "content": "Markdown lesson with learning objectives, step-by-step explanation, accurate examples, a short activity, 3 practice questions and a recap.",
          "contentType": "Text",
          "sequence": 1,
          "durationMinutes": 20
        }}
      ]
    }}
  ]
}}

Requirements:
- Create 2 to 8 chapters, in a logical learning order.
- Each chapter must have 1 to 5 lessons.
- Make lesson content genuinely useful, not placeholders.
- Match the requested teaching language and target audience.
- Include examples and practice questions appropriate to the subject.
- Do not claim that sources were consulted. Do not invent citations or factual references.
- Keep the complete response concise enough to fit in a normal course draft.
- Return JSON only. Do not add fields or markdown fences.
""".strip()
