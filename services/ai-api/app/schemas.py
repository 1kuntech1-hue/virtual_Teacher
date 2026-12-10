from pydantic import BaseModel, ConfigDict, Field


class ChatRequest(BaseModel):
    model_config = ConfigDict(str_strip_whitespace=True)
    message: str = Field(min_length=1, max_length=8000)
    conversation_id: str | None = Field(default=None, max_length=100)
    subject: str | None = Field(default=None, max_length=100)
    learner_level: str | None = Field(default=None, max_length=60)


class ChatResponse(BaseModel):
    answer: str
    mode: str
    conversation_id: str | None = None
