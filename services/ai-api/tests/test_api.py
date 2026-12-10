from fastapi.testclient import TestClient

from app.main import app

client = TestClient(app)

def test_live_health() -> None:
    response = client.get("/health/live")
    assert response.status_code == 200
    assert response.json()["service"] == "ai-api"

def test_demo_chat() -> None:
    response = client.post("/api/v1/chat", json={"message": "Explain photosynthesis"})
    assert response.status_code == 200
    assert response.json()["mode"] == "demo"
    assert "Demo mode" in response.json()["answer"]

def test_empty_message_rejected() -> None:
    assert client.post("/api/v1/chat", json={"message": "   "}).status_code == 422

def test_message_over_limit_rejected() -> None:
    assert client.post("/api/v1/chat", json={"message": "x" * 8001}).status_code == 422
