from fastapi.testclient import TestClient

from app.main import app, chat_service
from app.schemas import (
    AvailableModel,
    AvailableModelsResponse,
    ChapterGenerationResponse,
    CoursePlanResponse,
    PlannedChapter,
    PlannedSection,
)

client = TestClient(app)


def test_live_health() -> None:
    response = client.get("/health/live")
    assert response.status_code == 200
    assert response.json()["service"] == "ai-api"


def test_demo_chat(monkeypatch) -> None:
    monkeypatch.setattr(chat_service.settings, "ollama_enabled", False)
    response = client.post("/api/v1/chat", json={"message": "Explain photosynthesis"})
    assert response.status_code == 200
    assert response.json()["mode"] == "demo"


def test_empty_message_rejected() -> None:
    assert client.post("/api/v1/chat", json={"message": "   "}).status_code == 422


def test_message_over_limit_rejected() -> None:
    assert client.post("/api/v1/chat", json={"message": "x" * 8001}).status_code == 422


def test_course_outline_request_validation(monkeypatch) -> None:
    monkeypatch.setattr(chat_service.settings, "ollama_enabled", False)
    response = client.post("/api/v1/course-outline", json={
        "courseTitle": "Python Basics",
        "syllabusText": "Variables and data types",
        "teachingLanguage": "English",
    })
    assert response.status_code == 503


def test_course_outline_requires_syllabus() -> None:
    response = client.post("/api/v1/course-outline", json={
        "courseTitle": "Python Basics",
        "syllabusText": " ",
    })
    assert response.status_code == 422


def test_model_list_endpoint(monkeypatch) -> None:
    async def fake_list_models():
        return AvailableModelsResponse(models=[
            AvailableModel(name="gemma3:4b", size=3_300_000_000),
            AvailableModel(name="llama3.1:8b", size=4_900_000_000),
        ])

    monkeypatch.setattr(chat_service, "list_models", fake_list_models)
    response = client.get("/api/v1/models")
    assert response.status_code == 200
    assert [model["name"] for model in response.json()["models"]] == [
        "gemma3:4b", "llama3.1:8b"
    ]


def test_course_plan_endpoint(monkeypatch) -> None:
    async def fake_plan(request):
        return CoursePlanResponse(
            model=request.model,
            course_title=request.course_title,
            subject=request.subject or "Python",
            overview="A beginner Python course.",
            chapters=[
                PlannedChapter(
                    title="Python foundations",
                    description="Learn core concepts.",
                    learning_objectives=["Explain variables"],
                    sections=[PlannedSection(
                        title="Variables and data types",
                        description="Create and use variables with basic Python types.",
                        learning_objectives=["Declare variables and identify basic types"],
                        sequence=1,
                    )],
                    sequence=1,
                )
            ],
        )

    monkeypatch.setattr(chat_service, "generate_course_plan", fake_plan)
    response = client.post("/api/v1/course-plan", json={
        "courseTitle": "Python Programming",
        "sourceMode": "topic",
        "sourceText": "Teach Python to beginners",
        "model": "gemma3:4b",
    })
    assert response.status_code == 200
    assert response.json()["chapters"][0]["title"] == "Python foundations"
    assert response.json()["requiresTeacherReview"] is True


def test_chapter_generation_endpoint(monkeypatch) -> None:
    async def fake_chapter(request):
        from app.schemas import GeneratedChapter, GeneratedLesson
        return ChapterGenerationResponse(
            model=request.model,
            chapter=GeneratedChapter(
                title=request.chapter_title,
                description="Core concepts",
                sequence=request.chapter_sequence,
                lessons=[GeneratedLesson(
                    title="Variables",
                    description="Understand variables",
                    content="# Variables\\nLearn variables with examples.",
                    sequence=1,
                    duration_minutes=15,
                )],
            ),
        )

    monkeypatch.setattr(chat_service, "generate_chapter", fake_chapter)
    response = client.post("/api/v1/course-chapter", json={
        "courseTitle": "Python Programming",
        "subject": "Python",
        "chapterTitle": "Python foundations",
        "chapterSequence": 1,
        "courseContext": "Course index with foundations chapter.",
        "sourceMode": "topic",
        "sourceText": "Python programming for beginners",
        "model": "gemma3:4b",
    })
    assert response.status_code == 200
    assert response.json()["chapter"]["lessons"][0]["title"] == "Variables"


def test_chapter_generation_requires_source() -> None:
    response = client.post("/api/v1/course-chapter", json={
        "courseTitle": "Python Programming",
        "subject": "Python",
        "chapterTitle": "Python foundations",
        "chapterSequence": 1,
        "courseContext": "Course index.",
        "sourceMode": "topic",
        "sourceText": " ",
        "model": "gemma3:4b",
    })
    assert response.status_code == 422

def test_chapter_payload_normalizes_common_ollama_variations() -> None:
    import json

    payload = {
        "chapter": {
            "title": "Python foundations",
            "lessons": [{
                "title": "Variables",
                "description": "Understand variables",
                "content": "A lesson about variables.",
                "contentType": "markdown",
                "durationMinutes": "15 minutes",
            }],
        },
    }
    result = chat_service._validate_chapter_payload(json.dumps(payload))
    lesson = result.chapter.lessons[0]
    assert lesson.content_type == "Text"
    assert lesson.sequence == 1
    assert lesson.duration_minutes == 10
    assert result.chapter.sequence == 1



def test_teaching_plan_endpoint(monkeypatch) -> None:
    from app.schemas import TeachingBoardAction, TeachingPlanResponse, TeachingSegment

    async def fake_plan(request):
        return TeachingPlanResponse(
            model=request.model,
            course_title=request.course_title,
            lesson_title=request.lesson_title,
            teaching_goal="Explain variables with a practical example.",
            omitted_material=["Repeated administrative introduction"],
            segments=[
                TeachingSegment(
                    sequence=9,
                    purpose="Introduce variables",
                    spoken_text="Think of a variable as a labelled box that stores a value.",
                    expression="warm",
                    gesture="explain",
                    gaze_target="smart_board",
                    head_movement="turn_to_board",
                    hand_gesture="point_right",
                    body_movement="turn_to_board",
                    gesture_intensity="moderate",
                    board_interaction="point_at_board",
                    board_actions=[
                        TeachingBoardAction(
                            action="draw_diagram",
                            title="A labelled variable",
                            content="age = 15",
                            visual_brief="Draw a labelled box named age containing 15.",
                        )
                    ],
                    check_understanding=True,
                )
            ],
            closing_question="What value is stored in age?",
        )

    monkeypatch.setattr(chat_service, "generate_teaching_plan", fake_plan)
    response = client.post("/api/v1/teaching/prepare", json={
        "courseTitle": "Python Programming",
        "subject": "Programming",
        "lessonTitle": "Variables",
        "lessonContent": "Variables store values. Administrative note: click next to continue.",
        "model": "gemma3:4b",
    })
    assert response.status_code == 200
    body = response.json()
    assert body["teachingGoal"].startswith("Explain variables")
    assert body["omittedMaterial"] == ["Repeated administrative introduction"]
    assert body["segments"][0]["boardActions"][0]["action"] == "draw_diagram"
    assert body["segments"][0]["gazeTarget"] == "smart_board"
    assert body["segments"][0]["headMovement"] == "turn_to_board"
    assert body["segments"][0]["handGesture"] == "point_right"
    assert body["segments"][0]["bodyMovement"] == "turn_to_board"
    assert body["segments"][0]["gestureIntensity"] == "moderate"
    assert body["segments"][0]["boardInteraction"] == "point_at_board"
    assert body["requiresTeacherReview"] is True


def test_teaching_plan_requires_lesson_content() -> None:
    response = client.post("/api/v1/teaching/prepare", json={
        "courseTitle": "Python Programming",
        "subject": "Programming",
        "lessonTitle": "Variables",
        "lessonContent": " ",
        "model": "gemma3:4b",
    })
    assert response.status_code == 422


def test_avatar_render_requires_configured_colab_worker(monkeypatch) -> None:
    from app.main import settings

    monkeypatch.setattr(settings, "avatar_worker_base_url", "")
    monkeypatch.setattr(settings, "avatar_worker_token", "")
    response = client.post(
        "/api/v1/avatar/render",
        files={
            "image": ("teacher.png", b"fake-image", "image/png"),
            "audio": ("speech.wav", b"fake-audio", "audio/wav"),
        },
        data={"resolution": "480p", "use_int8": "true"},
    )
    assert response.status_code == 503
    assert "Colab worker" in response.json()["detail"]

def test_infinitetalk_render_requires_configured_colab_worker(monkeypatch) -> None:
    from app.main import settings

    monkeypatch.setattr(settings, "infinitetalk_worker_base_url", "")
    monkeypatch.setattr(settings, "infinitetalk_worker_token", "")
    response = client.post(
        "/api/v1/avatar/infinitetalk/render",
        files={
            "image": ("teacher.png", b"fake-image", "image/png"),
            "audio": ("speech.wav", b"fake-audio", "audio/wav"),
        },
        data={"resolution": "480p"},
    )
    assert response.status_code == 503
    assert "InfiniteTalk Colab worker" in response.json()["detail"]

def test_infinitetalk_worker_source_is_valid_python() -> None:
    import ast
    from pathlib import Path

    worker_path = Path(__file__).resolve().parents[1] / "colab" / "infinitetalk_worker.py"
    ast.parse(worker_path.read_text(encoding="utf-8"), filename=str(worker_path))
