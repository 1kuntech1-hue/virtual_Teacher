from typing import Literal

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
    model: str | None = Field(default=None, max_length=160)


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
    model: str | None = None
    is_ai_generated: bool = True
    requires_teacher_review: bool = True
    chapters: list[GeneratedChapter] = Field(min_length=1, max_length=30)


class AvailableModel(ApiModel):
    name: str
    size: int | None = None
    modified_at: str | None = None
    parameter_size: str | None = None
    quantization_level: str | None = None


class AvailableModelsResponse(ApiModel):
    provider: str = "ollama"
    models: list[AvailableModel]


class CoursePlanRequest(ApiModel):
    course_title: str = Field(min_length=1, max_length=160)
    index_title: str = Field(default="Detailed Course Index", min_length=1, max_length=160)
    subject: str | None = Field(default=None, max_length=100)
    source_mode: Literal["topic", "notes", "hybrid"] = "topic"
    source_text: str = Field(min_length=1, max_length=40000)
    target_audience: str | None = Field(default=None, max_length=200)
    curriculum_depth: Literal["standard", "comprehensive"] = "comprehensive"
    generation_instructions: str | None = Field(default=None, max_length=12000)
    teaching_language: str = Field(default="English", min_length=2, max_length=40)
    model: str = Field(min_length=1, max_length=160)


class PlannedSection(ApiModel):
    title: str = Field(min_length=1, max_length=180)
    description: str = Field(default="", max_length=1000)
    learning_objectives: list[str] = Field(default_factory=list, max_length=8)
    sequence: int = Field(ge=1, le=15)


class PlannedChapter(ApiModel):
    title: str = Field(min_length=1, max_length=160)
    description: str = Field(default="", max_length=1000)
    learning_objectives: list[str] = Field(default_factory=list, max_length=12)
    sections: list[PlannedSection] = Field(min_length=1, max_length=15)
    sequence: int = Field(ge=1, le=30)


class CoursePlanResponse(ApiModel):
    provider: str = "ollama"
    model: str
    course_title: str
    index_title: str = "Detailed Course Index"
    subject: str
    overview: str
    prerequisites: list[str] = Field(default_factory=list, max_length=20)
    learning_outcomes: list[str] = Field(default_factory=list, max_length=20)
    chapters: list[PlannedChapter] = Field(min_length=1, max_length=30)
    requires_teacher_review: bool = True


class ChapterGenerationRequest(ApiModel):
    course_title: str = Field(min_length=1, max_length=160)
    subject: str = Field(min_length=1, max_length=100)
    chapter_title: str = Field(min_length=1, max_length=160)
    chapter_description: str = Field(default="", max_length=1000)
    chapter_sequence: int = Field(ge=1, le=30)
    course_context: str = Field(min_length=1, max_length=40000)
    source_mode: Literal["topic", "notes", "hybrid"] = "topic"
    source_text: str = Field(min_length=1, max_length=40000)
    target_audience: str | None = Field(default=None, max_length=200)
    generation_instructions: str | None = Field(default=None, max_length=4000)
    teaching_language: str = Field(default="English", min_length=2, max_length=40)
    model: str = Field(min_length=1, max_length=160)


class ChapterGenerationResponse(ApiModel):
    provider: str = "ollama"
    model: str
    chapter: GeneratedChapter
    requires_teacher_review: bool = True


class ChapterReviewRequest(ApiModel):
    course_title: str = Field(min_length=1, max_length=160)
    chapter: GeneratedChapter
    teaching_language: str = Field(default="English", min_length=2, max_length=40)
    model: str = Field(min_length=1, max_length=160)


class ReviewFinding(ApiModel):
    severity: Literal["info", "warning", "critical"]
    area: str
    message: str
    suggestion: str = ""


class ChapterReviewResponse(ApiModel):
    provider: str = "ollama"
    model: str
    overall_assessment: str
    findings: list[ReviewFinding] = Field(default_factory=list, max_length=40)
    ready_for_teacher_approval: bool


class PullModelRequest(ApiModel):
    model: str = Field(min_length=1, max_length=160, pattern=r"^[A-Za-z0-9][A-Za-z0-9._:/-]*$")


class TeachingPlanRequest(ApiModel):
    course_title: str = Field(min_length=1, max_length=160)
    subject: str = Field(min_length=1, max_length=100)
    lesson_title: str = Field(min_length=1, max_length=180)
    lesson_description: str = Field(default="", max_length=2000)
    lesson_content: str = Field(min_length=1, max_length=40000)
    target_audience: str = Field(default="General learners", max_length=200)
    learner_level: str = Field(default="Beginner", max_length=80)
    teaching_language: str = Field(default="English", min_length=2, max_length=40)
    teacher_instructions: str | None = Field(default=None, max_length=12000)
    learner_context: str | None = Field(default=None, max_length=8000)
    model: str = Field(min_length=1, max_length=160)
    max_segments: int = Field(default=12, ge=3, le=30)


class TeachingBoardAction(ApiModel):
    action: Literal[
        "write_text", "draw_diagram", "show_formula", "show_code",
        "highlight", "clear_board", "show_image"
    ]
    title: str = Field(default="", max_length=180)
    content: str = Field(default="", max_length=8000)
    visual_brief: str = Field(default="", max_length=2000)
    language: str | None = Field(default=None, max_length=40)


class TeachingSegment(ApiModel):
    sequence: int = Field(ge=1, le=30)
    purpose: str = Field(min_length=1, max_length=240)
    spoken_text: str = Field(min_length=1, max_length=5000)
    expression: Literal[
        "neutral", "warm", "curious", "enthusiastic", "serious",
        "empathetic", "encouraging", "surprised", "thinking"
    ] = "warm"
    gesture: Literal[
        "none", "open_hands", "explain", "point_to_board", "count",
        "nod", "think", "encourage"
    ] = "none"
    gaze_target: Literal["student", "camera", "smart_board", "thinking_away", "natural_shift"] = "student"
    head_movement: Literal["steady", "nod", "turn_to_board", "tilt", "natural_speech"] = "steady"
    hand_gesture: Literal[
        "none", "open_palms", "point_left", "point_right", "count_one",
        "count_two", "count_three", "illustrate_size", "compare", "emphasis", "demonstrate"
    ] = "none"
    body_movement: Literal[
        "still", "lean_forward", "shift_weight", "turn_to_board", "open_posture", "natural_speech"
    ] = "still"
    gesture_intensity: Literal["subtle", "moderate", "expressive"] = "moderate"
    board_interaction: Literal[
        "none", "look_at_board", "point_at_board", "write_on_board", "present_board"
    ] = "none"
    board_actions: list[TeachingBoardAction] = Field(default_factory=list, max_length=8)
    check_understanding: bool = False


class TeachingPlanResponse(ApiModel):
    provider: str = "ollama"
    model: str
    course_title: str
    lesson_title: str
    teaching_goal: str
    omitted_material: list[str] = Field(default_factory=list, max_length=30)
    segments: list[TeachingSegment] = Field(min_length=1, max_length=30)
    closing_question: str
    requires_teacher_review: bool = True
