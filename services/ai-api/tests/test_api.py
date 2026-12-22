from fastapi.testclient import TestClient

from app.main import app, chat_service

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


def test_course_outline_request_validation() -> None:
    response = client.post("/api/v1/course-outline", json={
        "courseTitle": "Python Basics",
        "syllabusText": "Variables and data types",
        "teachingLanguage": "English",
    })
    # The route validates the request before attempting Ollama.
    assert response.status_code in {200, 503}


def test_course_outline_requires_syllabus() -> None:
    response = client.post("/api/v1/course-outline", json={
        "courseTitle": "Python Basics",
        "syllabusText": " ",
    })
    assert response.status_code == 422
