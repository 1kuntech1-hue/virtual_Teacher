from pydantic import BaseModel, ConfigDict, Field
from pydantic.alias_generators import to_camel


class ApiModel(BaseModel):
    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=True, str_strip_whitespace=True)


class ChatRequest(BaseModel):
    model_config = ConfigDict(str_strip_whitespace=True)
    message: str = Field(min_length=1, max_length=8000)
    conversation_id: str | None = Field(default=None, max_length=100)
    subject: str | None = Field(default=None, max_length=100)
    learner_level: str | None = Field(default=None, max_length=60)


class ChatResponse(ApiModel):
    answer: str
    mode: str
    conversation_id: str | None = None


class CourseOutlineRequest(ApiModel):
    course_title: str = Field(min_length=1, max_length=160)
    subject: str | None = Field(default=None, max_length=100)
    syllabus_text: str = Field(min_length=1, max_length=12000)
    target_audience: str | None = Field(default=None, max_length=200)
    teaching_language: str = Field(default="English", min_length=2, max_length=40)


class GeneratedLesson(ApiModel):
    title: str = Field(min_length=1, max_length=160)
    description: str = Field(default="", max_length=1000)
    content: str = Field(min_length=1, max_length=12000)
    content_type: str = Field(default="Text", pattern="^Text$")
    sequence: int = Field(default=1, ge=1, le=20)
    duration_minutes: int = Field(default=10, ge=1, le=180)


class GeneratedChapter(ApiModel):
    title: str = Field(min_length=1, max_length=160)
    description: str = Field(default="", max_length=1000)
    sequence: int = Field(default=1, ge=1, le=30)
    lessons: list[GeneratedLesson] = Field(min_length=1, max_length=8)


class CourseOutlineResponse(ApiModel):
    provider: str = "ollama"
    is_ai_generated: bool = True
    requires_teacher_review: bool = True
    chapters: list[GeneratedChapter] = Field(min_length=1, max_length=30)
