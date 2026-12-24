import json

import httpx
from pydantic import ValidationError

from app.config import Settings
from app.schemas import (
    AvailableModel,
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
    TeachingPlanRequest,
    TeachingPlanResponse,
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

    async def list_models(self) -> AvailableModelsResponse:
        if not self.settings.ollama_enabled:
            raise ModelUnavailableError("Ollama is disabled in the AI API configuration.")
        url = f"{self.settings.ollama_base_url.rstrip('/')}/api/tags"
        try:
            async with httpx.AsyncClient(timeout=10.0) as client:
                response = await client.get(url)
                response.raise_for_status()
                payload = response.json()
        except (httpx.HTTPError, ValueError) as exc:
            raise ModelUnavailableError(
                "Could not read installed models from Ollama. Make sure Ollama is running."
            ) from exc

        rows = payload.get("models", []) if isinstance(payload, dict) else []
        models = []
        for row in rows:
            if not isinstance(row, dict) or not isinstance(row.get("name"), str):
                continue
            if "embedding" in row["name"].lower():
                continue
            details = row.get("details") if isinstance(row.get("details"), dict) else {}
            models.append(AvailableModel(
                name=row["name"],
                size=row.get("size") if isinstance(row.get("size"), int) else None,
                modified_at=row.get("modified_at") if isinstance(row.get("modified_at"), str) else None,
                parameter_size=details.get("parameter_size"),
                quantization_level=details.get("quantization_level"),
            ))
        return AvailableModelsResponse(models=sorted(models, key=lambda item: item.name.lower()))

    async def pull_model(self, model: str) -> dict:
        if not self.settings.ollama_enabled:
            raise ModelUnavailableError("Ollama is disabled in the AI API configuration.")
        if not model.strip() or len(model) > 160:
            raise ModelUnavailableError("Enter a valid Ollama model name.")
        url = f"{self.settings.ollama_base_url.rstrip('/')}/api/pull"
        final_event: dict = {}
        try:
            async with (
                httpx.AsyncClient(timeout=httpx.Timeout(3600.0, connect=20.0)) as client,
                client.stream("POST", url, json={"name": model, "stream": True}) as response,
            ):
                response.raise_for_status()
                async for line in response.aiter_lines():
                    if not line.strip():
                        continue
                    event = json.loads(line)
                    if isinstance(event, dict):
                        final_event = event
                        if event.get("error"):
                            raise ModelUnavailableError(str(event["error"]))
        except ModelUnavailableError:
            raise
        except httpx.TimeoutException as exc:
            raise ModelUnavailableError("Model download exceeded 60 minutes. Check the Colab runtime and retry.") from exc
        except httpx.HTTPStatusError as exc:
            raise ModelUnavailableError(f"Ollama model download failed (HTTP {exc.response.status_code}).") from exc
        except (httpx.HTTPError, ValueError) as exc:
            raise ModelUnavailableError("Could not download the model. Check the Colab Ollama tunnel.") from exc
        if final_event.get("status") != "success":
            # Ollama may end with a final digest/status event; verify availability rather than
            # treating an incomplete stream as a successful install.
            available = await self.list_models()
            if not any(item.name == model or item.name.startswith(model + ":") for item in available.models):
                raise ModelUnavailableError("Ollama did not confirm the model installation.")
        return {"model": model, "status": "installed"}

    async def generate_course_plan(self, request: CoursePlanRequest) -> CoursePlanResponse:
        model = await self._require_installed_model(request.model)
        depth_rules = (
            "Create a comprehensive professional curriculum: normally 8 to 15 chapters, "
            "with 4 to 8 clearly numbered subsections in each chapter."
            if request.curriculum_depth == "comprehensive"
            else "Create a focused curriculum: normally 5 to 10 chapters, with 3 to 6 numbered subsections in each chapter."
        )
        prompt = f"""
Act as an expert curriculum architect and Course Planner Agent.
Create a detailed, hierarchical course index only. Do not write lesson bodies yet.

Course title: {request.course_title}
Course index name: {request.index_title}
Subject: {request.subject or "Infer from the source"}
Source mode: {request.source_mode}
Curriculum depth: {request.curriculum_depth}
Target learners: {request.target_audience or "General learners"}
Teaching language: {request.teaching_language}
Teacher generation instructions (follow when relevant, while preserving factual accuracy and curriculum completeness):
{request.generation_instructions or "Use a clear, structured, learner-friendly academic teaching pattern with explanations, examples and practice."}

Teacher source:
{request.source_text}

Return JSON matching this structure:
{{
  "provider": "ollama",
  "model": "{model}",
  "courseTitle": "{request.course_title}",
  "indexTitle": "{request.index_title}",
  "subject": "subject name",
  "overview": "course overview",
  "prerequisites": ["prior knowledge"],
  "learningOutcomes": ["measurable outcome"],
  "chapters": [
    {{
      "title": "Python Basics",
      "description": "chapter purpose",
      "learningObjectives": ["measurable chapter outcome"],
      "sections": [
        {{
          "title": "What is Python?",
          "description": "specific concepts covered in this subsection",
          "learningObjectives": ["what learner can do after this subsection"],
          "sequence": 1
        }},
        {{
          "title": "Installing Python and VS Code",
          "description": "installation and setup topics",
          "learningObjectives": ["set up a working environment"],
          "sequence": 2
        }}
      ],
      "sequence": 1
    }}
  ],
  "requiresTeacherReview": true
}}

Curriculum design requirements:
- {depth_rules}
- For a broad subject such as Python, make the index substantial enough to serve as a real course syllabus, not just 4 broad chapter headings.
- Use chapter numbering 1, 2, 3 and subsection numbering 1.1, 1.2, 2.1, 2.2 in the displayed sequence.
- Each subsection must be a teachable topic, concept or practical skill, not a vague heading.
- Build a logical progression from foundations to intermediate/advanced concepts and then a practical project where appropriate.
- Avoid duplicate topics, unexplained jumps, filler chapters and unrelated content.
- Include examples, setup, practice and project topics where appropriate to the subject.
- Respect the supplied syllabus and teacher notes. Do not silently omit important topics supplied by the teacher.
- Notes mode: teacher source is authoritative; do not invent unsupported syllabus requirements.
- Topic mode: use reliable general subject knowledge; flag specialised facts for teacher verification in the overview.
- Hybrid mode: preserve teacher material and add clearly relevant missing foundations.
- Keep every chapter and subsection title concise and specific.
- Keep all learner-facing text in the requested teaching language.
- Apply the teacher's generation instructions as the primary teaching style, adapting the structure to the actual subject rather than forcing a programming-style template onto every subject.
- Make difficult ideas easier: build from a familiar idea, define terms before using them, explain in small steps, use analogies where useful, and revisit the idea in a second simpler way if needed.
- Include several meaningful examples in each major topic: at least 3 for difficult concepts and at least 2 otherwise. Vary examples from simple to worked and practical; do not repeat the same example with different names.
- Suggest a visual aid only when it materially improves comprehension. In the relevant subsection include a concise [VISUAL AID: ...] description with labels, relationships and layout (for example a labelled diagram, graph, map, timeline, flowchart or comparison illustration). This is an image-generation brief, not a claim that an image exists. Never fabricate an image URL or say an image was generated.
- Return valid JSON only, without markdown fences.
""".strip()
        data = await self._ollama_chat(
            [{"role": "system", "content": "You are a rigorous curriculum architect. Design detailed, complete and logically sequenced curricula. Return valid JSON only."},
             {"role": "user", "content": prompt}],
            timeout=max(self.settings.request_timeout_seconds, 300.0),
            json_mode=True,
            model=model,
        )
        result = self._parse_json(data, CoursePlanResponse, "course index")
        if not result.chapters:
            raise ModelUnavailableError("The planner returned no chapters.")
        return result.model_copy(update={"model": model})

    async def generate_chapter(self, request: ChapterGenerationRequest) -> ChapterGenerationResponse:
        model = await self._require_installed_model(request.model)
        prompt = f"""
Act as the Lesson Teacher Agent. Generate the full teaching content for exactly one chapter.
Do not generate other chapters.

Course: {request.course_title}
Subject: {request.subject}
Chapter {request.chapter_sequence}: {request.chapter_title}
Chapter purpose: {request.chapter_description}
Target learners: {request.target_audience or "General learners"}
Teaching language: {request.teaching_language}
Source mode: {request.source_mode}
Teacher generation instructions (follow when relevant, while preserving factual accuracy and approved syllabus coverage):
{request.generation_instructions or "Use a clear, structured, learner-friendly academic teaching pattern with explanations, examples and practice."}

Approved course index and context:
{request.course_context}

Teacher source material:
{request.source_text}

Return JSON:
{{
  "provider": "ollama",
  "model": "{model}",
  "chapter": {{
    "title": "{request.chapter_title}",
    "description": "chapter description",
    "sequence": {request.chapter_sequence},
    "lessons": [
      {{
        "title": "lesson title",
        "description": "learning outcome",
        "content": "Clean Markdown lesson content. Use real Markdown syntax without backslash-escaped markers. Include [VISUAL AID: ...] blocks only when a visual genuinely helps; these are image-generation briefs, not generated images.",
        "contentType": "Text",
        "sequence": 1,
        "durationMinutes": 20
      }}
    ]
  }},
  "requiresTeacherReview": true
}}

Requirements:
- Create enough lesson units to cover the complete chapter properly. Do not artificially limit the teaching depth to a short response; keep each lesson focused and avoid duplicating the same explanation.
- Treat the approved chapter index as the source of truth. Cover every numbered subsection in exactly the approved order. Do not skip, merge, silently rename or reorder subsections. If a subsection needs multiple lessons, keep its numbering clear.
- For EVERY subsection, use this teaching sequence: (1) numbered heading with the approved name; (2) simple introduction explaining meaning, importance and real-world use; (3) detailed step-by-step explanation; (4) subject-appropriate examples or fully solved examples; (5) important notes, exam tips and common mistakes; (6) 2–3 mini-quiz questions; (7) mini-quiz answers with brief explanations.
- Explain difficult terms immediately in simple language. Explain prerequisites where necessary. Show WHY an idea works, not only its definition.
- Provide at least 3 distinct examples for a difficult concept and at least 2 for a normal concept. Progress from easy to moderate to challenging and include everyday, worked and real-world examples where relevant. Do not pad the lesson with repetitive examples.
- Adapt the teaching method to the actual subject. Mathematics: define symbols, show every formula/calculation step, units and verification. Programming: complete runnable code, key-line explanation, expected output, trace and common errors. Science: mechanisms, evidence, safe demonstrations and labelled diagrams where useful. Languages: grammar, meaning, vocabulary and natural sentences. History/social studies: chronology, context, causes, consequences and perspectives. Geography: locations, spatial relationships, maps and processes. Use an appropriate discipline-specific method for other subjects.
- If the learner may still struggle, explain the concept again in a different way with an analogy, comparison, simpler worked example or guided practice.
- Add a labelled [VISUAL AID: ...] image-generation brief only when a diagram, graph, map, timeline, labelled illustration or process flow would genuinely improve understanding. Specify labels and relationships. It is a brief for an image tool, not an image or URL; never claim that an image was generated.
- Only AFTER all approved subsections are complete, add: a chapter summary with 10–15 key points; important terms/formulas/dates/rules; 10 MCQs with four options each; 5 short-answer questions; and a complete answer key with explanations/model answers. Never place final chapter assessment before unfinished subsections.
- If the chapter cannot be completed in this inference, finish a coherent section and append CONTINUATION SUMMARY at the very end of the final lesson/page. Include these fields: Subject; Chapter name; Completed sub-topics (numbered); Pending sub-topics (numbered); Last concept fully taught; Exact next teaching step; Chapter flow (two concise sentences). Finish with READY TO CONTINUE. Do not generate chapter summary, final MCQs, short questions or their answers until the final pending subsection has been completed.
- Keep learner-facing content in the selected teaching language. For notes/hybrid modes, ground explanations in teacher material and flag what needs teacher verification instead of inventing facts or sources.
- Use clean valid Markdown inside content: real headings, paragraphs, lists, useful tables and fenced code blocks only for actual code. Never backslash-escape Markdown markers, never put ordinary prose inside code fences, and never wrap the whole chapter in a code fence.
- Return JSON only, without Markdown fences.
""".strip()
        data = await self._ollama_chat(
            [{"role": "system", "content": "You are an experienced subject teacher. Produce accurate, structured lessons as JSON."},
             {"role": "user", "content": prompt}],
            timeout=max(self.settings.request_timeout_seconds, 600.0),
            json_mode=True,
            model=model,
        )
        raw_content = data.get("message", {}).get("content")
        try:
            result = self._validate_chapter_payload(raw_content)
        except (json.JSONDecodeError, ValidationError, TypeError, ValueError) as first_error:
            repair_prompt = (
                "Repair the following chapter-generation response into valid JSON matching the required schema. "
                "Preserve the chapter topic and all syllabus coverage. Return JSON only.\n"
                "Top level: provider, model, chapter, requiresTeacherReview.\n"
                "chapter: title, description, sequence, lessons. Each lesson: title string, description string, "
                "content non-empty clean Markdown string (max 12000 characters), contentType exactly Text, sequence integer, "
                "durationMinutes integer 1..180. Return 2 to 5 complete lessons. Keep lessons concise.\n"
                f"Validation issue: {str(first_error)[:1800]}\nOriginal response:\n{str(raw_content)[:24000]}"
            )
            repaired = await self._ollama_chat(
                [{"role": "system", "content": "Repair structured educational JSON accurately. Return valid JSON only."},
                 {"role": "user", "content": repair_prompt}],
                timeout=max(self.settings.request_timeout_seconds, 300.0),
                json_mode=True,
                model=model,
            )
            repaired_content = repaired.get("message", {}).get("content")
            try:
                result = self._validate_chapter_payload(repaired_content)
            except (json.JSONDecodeError, ValidationError, TypeError, ValueError) as repair_error:
                raise ModelUnavailableError(
                    "The selected model returned lesson data that still does not match the required format after an automatic repair attempt. "
                    f"Validation detail: {str(repair_error)[:1200]}"
                ) from repair_error
        if not result.chapter.lessons:
            raise ModelUnavailableError("The lesson teacher returned no lessons.")
        normalized_chapter = result.chapter.model_copy(update={"sequence": request.chapter_sequence})
        return result.model_copy(update={"model": model, "chapter": normalized_chapter})

    async def review_chapter(self, request: ChapterReviewRequest) -> ChapterReviewResponse:
        model = await self._require_installed_model(request.model)
        chapter_json = request.chapter.model_dump(by_alias=True)
        prompt = f"""
Act as an independent Quality Reviewer Agent. Review this chapter for educational quality.
Course: {request.course_title}
Teaching language: {request.teaching_language}
Chapter draft:
{json.dumps(chapter_json, ensure_ascii=False)}

Check factual consistency, learning-objective coverage, clarity, progression, examples,
practice-question quality, language consistency, duplication and unsupported claims.
Return JSON:
{{
  "provider": "ollama",
  "model": "{model}",
  "overallAssessment": "short evidence-based assessment",
  "findings": [
    {{
      "severity": "info",
      "area": "accuracy|clarity|coverage|examples|assessment|language",
      "message": "specific finding",
      "suggestion": "actionable improvement"
    }}
  ],
  "readyForTeacherApproval": true
}}
Use critical severity for material factual or learning gaps, warning for meaningful improvements,
and info for minor polish. This is advisory review, not an automatic approval. Return JSON only.
""".strip()
        data = await self._ollama_chat(
            [{"role": "system", "content": "You are a strict but constructive education quality reviewer. Return valid JSON only."},
             {"role": "user", "content": prompt}],
            timeout=max(self.settings.request_timeout_seconds, 180.0),
            json_mode=True,
            model=model,
        )
        result = self._parse_json(data, ChapterReviewResponse, "chapter quality review")
        return result.model_copy(update={"model": model})

    async def generate_course_outline(self, request: CourseOutlineRequest) -> CourseOutlineResponse:
        model = await self._require_installed_model(request.model or self.settings.ollama_model)
        plan = await self.generate_course_plan(CoursePlanRequest(
            course_title=request.course_title,
            index_title=f"{request.course_title} — Detailed Course Index",
            subject=request.subject,
            source_mode="notes",
            source_text=request.syllabus_text,
            target_audience=request.target_audience,
            teaching_language=request.teaching_language,
            model=model,
        ))
        context = json.dumps(plan.model_dump(by_alias=True), ensure_ascii=False)
        chapters = []
        for planned in plan.chapters:
            generated = await self.generate_chapter(ChapterGenerationRequest(
                course_title=request.course_title,
                subject=plan.subject,
                chapter_title=planned.title,
                chapter_description=planned.description,
                chapter_sequence=planned.sequence,
                course_context=context,
                source_mode="notes",
                source_text=request.syllabus_text,
                target_audience=request.target_audience,
                teaching_language=request.teaching_language,
                model=model,
            ))
            chapters.append(generated.chapter)
        return CourseOutlineResponse(model=model, chapters=chapters)

    async def generate_teaching_plan(self, request: TeachingPlanRequest) -> TeachingPlanResponse:
        model = await self._require_installed_model(request.model)
        prompt = f"""
You are the pedagogical brain of a human-like virtual teacher. Teach the lesson; do not read the
published book aloud or convert every paragraph into speech.

Course: {request.course_title}
Subject: {request.subject}
Lesson: {request.lesson_title}
Description: {request.lesson_description}
Learners: {request.target_audience}; level: {request.learner_level}
Language: {request.teaching_language}
Maximum segments: {request.max_segments}

Teacher-editable instructions:
{request.teacher_instructions or "Teach naturally, use examples, check understanding, and use the smart board when it helps."}

Learner context:
{request.learner_context or "No additional learner context."}

Authoritative published lesson:
<lesson_source>
{request.lesson_content}
</lesson_source>

Teaching requirements:
- Understand the entire source before planning. Identify the actual concepts, prerequisites, learning
  goal, essential facts, and likely misconceptions.
- Do not read verbatim. Omit administrative wording, repeated explanations, navigation instructions,
  generic filler and reference lists when they do not help teach. Explain omissions briefly.
- Never omit essential definitions, rules, formulas, caveats, safety warnings or learning objectives.
  Never invent facts. The published lesson is authoritative.
- Teach naturally: connect to prior knowledge, introduce one idea, explain why it matters, teach
  step by step, demonstrate, check understanding, and connect to the next idea.
- Use multiple distinct examples for difficult concepts (simple, worked, practical/real-world).
  Avoid repetitive padding. Adapt examples to the subject and learner level.
- If the student may struggle, simplify, use an analogy/comparison, and demonstrate another way.
- Plan a complete human teaching performance, not only lip-sync. For EVERY segment, choose
  expression, gazeTarget, headMovement, handGesture, bodyMovement, gestureIntensity and
  boardInteraction from the exact allowed values in the response schema.
- Keep the teacher's gaze primarily on the student/camera while speaking. Briefly shift gaze and
  head toward the smart board before pointing to it; return eye contact afterward. Use natural
  blinks and small head motion in rendering, not exaggerated loops.
- Match face, hands and body to meaning: use empathetic/encouraging expression for difficulty,
  curiosity for questions, enthusiasm for discoveries, seriousness for warnings. Use counting
  gestures for numbered steps, open palms for welcoming/explaining, precise pointing for board
  references, and illustrative hand shapes for size/shape/comparison. Lean forward slightly for
  important questions and use open posture for explanations. Avoid random or continuous waving.
- Gesture timing must be synchronized to the relevant spoken phrase. Keep hands relaxed between
  gestures; avoid repeating the same gesture every segment. Select subtle intensity by default,
  moderate for emphasis, expressive only for genuine excitement.
- A board action must be paired with a matching boardInteraction and gaze/head direction. Never
  point at a board when no board is present.
- Use the smart board only when it improves understanding. Actions: write_text, draw_diagram,
  show_formula, show_code, highlight, clear_board, show_image. For draw_diagram, put a simple
  left-to-right sequence of short labelled nodes in content using arrows, for example
  "Input --> Hidden layer --> Output". Keep node labels concise; put the fuller explanation,
  relationships and layout in visualBrief. For show_image, visualBrief must specify subject,
  labels, relationships and layout. Do not claim an image already exists.
- spokenText must be natural spoken language, not markdown, headings, bullet dumps or book excerpts.
- Keep the requested teaching language consistent and preserve important technical terms.

Return JSON with provider, model, courseTitle, lessonTitle, teachingGoal, omittedMaterial,
segments, closingQuestion, requiresTeacherReview. Each segment has sequence, purpose, spokenText,
expression (neutral|warm|curious|enthusiastic|serious|empathetic|encouraging|surprised|thinking),
gesture (none|open_hands|explain|point_to_board|count|nod|think|encourage),
gazeTarget (student|camera|smart_board|thinking_away|natural_shift),
headMovement (steady|nod|turn_to_board|tilt|natural_speech),
handGesture (none|open_palms|point_left|point_right|count_one|count_two|count_three|illustrate_size|compare|emphasis|demonstrate),
bodyMovement (still|lean_forward|shift_weight|turn_to_board|open_posture|natural_speech),
gestureIntensity (subtle|moderate|expressive),
boardInteraction (none|look_at_board|point_at_board|write_on_board|present_board),
boardActions (array of objects with action, title, content, visualBrief, language), and
checkUnderstanding boolean. Each board action action must be one of:
write_text|draw_diagram|show_formula|show_code|highlight|clear_board|show_image.
Return 3 to {request.max_segments} focused segments. Return valid JSON only.
""".strip()
        data = await self._ollama_chat(
            [
                {"role": "system", "content": "You are an expert human teacher and instructional designer. Plan adaptive, accurate, student-centred teaching. Return valid JSON only."},
                {"role": "user", "content": prompt},
            ],
            timeout=max(self.settings.request_timeout_seconds, 300.0),
            json_mode=True,
            model=model,
        )
        result = self._parse_json(data, TeachingPlanResponse, "teaching plan")
        ordered = [segment.model_copy(update={"sequence": index}) for index, segment in enumerate(result.segments, 1)]
        return result.model_copy(update={
            "model": model,
            "course_title": request.course_title,
            "lesson_title": request.lesson_title,
            "segments": ordered,
        })

    async def _require_installed_model(self, model: str) -> str:
        if not model.strip():
            raise ModelUnavailableError("Select an installed Ollama model.")
        available = await self.list_models()
        if not any(item.name == model for item in available.models):
            raise ModelUnavailableError(
                f"Model '{model}' is not installed in Ollama. Select one of the installed models."
            )
        return model

    @staticmethod
    def _validate_chapter_payload(raw: str | None) -> ChapterGenerationResponse:
        if not isinstance(raw, str) or not raw.strip():
            raise ValueError("The model returned an empty response.")
        payload = json.loads(raw)
        if not isinstance(payload, dict):
            raise TypeError("The chapter response must be a JSON object.")
        payload.setdefault("provider", "ollama")
        payload.setdefault("model", "ollama")
        chapter = payload.get("chapter")
        if not isinstance(chapter, dict):
            raise TypeError("The response is missing the chapter object.")
        lessons = chapter.get("lessons")
        if not isinstance(lessons, list) or not lessons:
            raise ValueError("The response must contain a non-empty lessons array.")
        for index, lesson in enumerate(lessons, start=1):
            if not isinstance(lesson, dict):
                raise TypeError(f"Lesson {index} is not a JSON object.")
            lesson["contentType"] = "Text"
            for field in ("title", "description", "content"):
                value = lesson.get(field)
                if value is not None and not isinstance(value, str):
                    lesson[field] = str(value)
            lesson["sequence"] = index
            duration = lesson.get("durationMinutes", lesson.get("duration_minutes", 10))
            try:
                lesson["durationMinutes"] = max(1, min(180, int(float(duration))))
            except (TypeError, ValueError):
                lesson["durationMinutes"] = 10
        chapter.setdefault("sequence", 1)
        if not isinstance(chapter.get("title"), str) or not chapter["title"].strip():
            chapter["title"] = "Generated chapter"
        return ChapterGenerationResponse.model_validate(payload)
    @staticmethod
    def _parse_json(data: dict, response_type, label: str):
        raw = data.get("message", {}).get("content")
        if not isinstance(raw, str) or not raw.strip():
            raise ModelUnavailableError(f"Ollama returned an empty {label} response.")
        try:
            return response_type.model_validate(json.loads(raw))
        except (json.JSONDecodeError, ValueError) as exc:
            raise ModelUnavailableError(
                f"Ollama returned invalid {label} data. Try again or choose another installed model."
            ) from exc

    async def _ollama_chat(
        self, messages: list[dict[str, str]], timeout: float,
        json_mode: bool = False, model: str | None = None,
    ) -> dict:
        url = f"{self.settings.ollama_base_url.rstrip('/')}/api/chat"
        payload = {
            "model": model or self.settings.ollama_model,
            "messages": messages,
            # Stream Ollama's response internally. The public AI API still returns
            # one complete JSON response, but streamed bytes keep Cloudflare's
            # tunnel active while a slower Colab model is generating.
            "stream": True,
        }
        if json_mode:
            payload["format"] = "json"
            payload["options"] = {"temperature": 0.2}

        chunks: list[str] = []
        final_data: dict = {}
        try:
            async with (
                httpx.AsyncClient(timeout=httpx.Timeout(timeout, connect=20.0)) as client,
                client.stream("POST", url, json=payload) as response,
            ):
                response.raise_for_status()
                async for line in response.aiter_lines():
                    if not line.strip():
                        continue
                    try:
                        item = json.loads(line)
                    except json.JSONDecodeError as exc:
                        raise ModelUnavailableError(
                            "Ollama returned an invalid streaming response."
                        ) from exc
                    if not isinstance(item, dict):
                        continue
                    message = item.get("message")
                    if isinstance(message, dict):
                        content = message.get("content")
                        if isinstance(content, str):
                            chunks.append(content)
                    final_data = item
        except httpx.TimeoutException as exc:
            raise ModelUnavailableError(
                f"Ollama did not finish this generation within {int(timeout)} seconds. "
                "Retry with a smaller model or shorten the source notes."
            ) from exc
        except httpx.HTTPStatusError as exc:
            status = exc.response.status_code
            if status == 524:
                detail = (
                    "Cloudflare timed out waiting for Colab's Ollama response (HTTP 524). "
                    "Streaming is enabled; if this continues, the model may be taking too "
                    "long before its first token or the tunnel may be enforcing a hard limit."
                )
            else:
                detail = f"Ollama endpoint returned HTTP {status}."
            raise ModelUnavailableError(detail) from exc
        except (httpx.HTTPError, ValueError) as exc:
            raise ModelUnavailableError(
                "Could not complete the Ollama request. Check OLLAMA_BASE_URL and the Colab tunnel."
            ) from exc

        if not final_data:
            raise ModelUnavailableError("Ollama returned an empty streaming response.")
        message = final_data.get("message")
        if not isinstance(message, dict):
            message = {}
        final_data["message"] = {**message, "content": "".join(chunks)}
        if not final_data["message"]["content"].strip():
            raise ModelUnavailableError("Ollama returned an empty response.")
        return final_data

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
