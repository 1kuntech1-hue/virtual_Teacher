"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import type { ChangeEvent, FormEvent, ReactNode } from "react";

type Model = { name: string; size?: number; parameterSize?: string; quantizationLevel?: string };
type PlannedSection = { title: string; description: string; learningObjectives: string[]; sequence: number };
type PlannedChapter = { title: string; description: string; learningObjectives: string[]; sections: PlannedSection[]; sequence: number };
type SavedPlanDraft = {
  plan: CoursePlan;
  sourceMode?: "topic" | "notes" | "hybrid";
  subject?: string;
  sourceText?: string;
  outlineText?: string;
  audience?: string;
  language?: string;
  model?: string;
  curriculumDepth?: "standard" | "comprehensive";
  generationInstructions?: string;
  updatedAtUtc?: string;
};
type CoursePlan = {
  provider: string; model: string; courseTitle: string; indexTitle: string; subject: string; overview: string;
  prerequisites: string[]; learningOutcomes: string[]; chapters: PlannedChapter[];
  requiresTeacherReview: boolean;
};
type GeneratedLesson = {
  title: string; description: string; content: string; contentType: string;
  sequence: number; durationMinutes: number;
};
type GeneratedChapter = { title: string; description: string; sequence: number; lessons: GeneratedLesson[] };
type SavedLesson = GeneratedLesson & { id: string; isPublished?: boolean };
type SavedChapter = { id: string; title: string; description: string; sequence: number; lessons: SavedLesson[] };
type ReviewFinding = { severity: "info" | "warning" | "critical"; area: string; message: string; suggestion: string };
type ChapterReview = {
  overallAssessment: string; findings: ReviewFinding[]; readyForTeacherApproval: boolean;
};
type Props = { courseId: string; tenantId: string; courseTitle: string; creationMode: "guided" | "full"; initialSourceMode?: "topic" | "notes" | "hybrid"; onSaved: () => void | Promise<void>; onOpenDocument: () => void };

const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
const COURSE_API = "/api/v1/tenant/teacher/courses";

async function csrfToken(): Promise<string> {
  const response = await fetch(API + "/api/v1/auth/csrf", { credentials: "include", cache: "no-store" });
  const data = await response.json().catch(() => null);
  if (!response.ok || !data?.requestToken) throw new Error("Security token unavailable. Refresh and try again.");
  return data.requestToken;
}

async function request<T>(path: string, tenantId: string, method = "GET", body?: unknown, signal?: AbortSignal): Promise<T> {
  const headers = new Headers({ "X-Tenant-Id": tenantId });
  if (body !== undefined) headers.set("Content-Type", "application/json");
  if (method !== "GET") headers.set("X-CSRF-TOKEN", await csrfToken());
  const response = await fetch(API + path, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
    credentials: "include", cache: "no-store", signal,
  });
  const data = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) throw new Error(data?.detail || data?.error || data?.title || `Request failed (${response.status})`);
  return data as T;
}


const PROMPT_PRESETS: { id: string; label: string; prompt: string }[] = [
  { id: "default", label: "Universal teacher · all subjects", prompt: `ROLE
You are an expert, experienced, patient teacher writing a complete chapter for the Virtual Teacher LMS. Teach as if you are personally teaching a real student: accurate, encouraging, engaging, detailed and easy to follow.

COURSE CONTEXT
Subject: Use the subject supplied by the course.
Class / learner level: Use the target learner level supplied by the course.
Chapter name: Use the selected chapter title.
Approved sub-topics: Cover every sub-topic in the approved course index, in exactly the same order. If no list exists, identify and organise the essential sub-topics yourself.
Teaching language: Use the selected language. For Hinglish, naturally mix simple Hindi and English as a real teacher would.

NON-NEGOTIABLE RULES
1. Never skip, silently merge, or rename an approved sub-topic.
2. Adapt the teaching method to the subject. Never force a coding template onto other subjects.
3. Start from prerequisite knowledge; explain missing foundations briefly.
4. Define every difficult or unfamiliar word in simple language immediately, with its meaning in brackets.
5. Explain what an idea means, why it matters, how it works, and where it is used. Teach in small logical steps.
6. Give at least 3 different examples for every difficult concept and at least 2 for a normal concept. Move from easy to moderate to challenging. Include everyday and real-world examples where appropriate; do not repeat examples with superficial changes.
7. If a student may still struggle, explain the same concept another way using an analogy, comparison, simpler explanation, visual explanation, and guided practice.
8. Never skip reasoning or working. Show every calculation step, unit, intermediate result, code output, date/context, or language rule needed to understand the answer.
9. Use a diagram, labelled illustration, graph, map, timeline, flowchart, or comparison table whenever it would genuinely improve understanding. Add a labelled [VISUAL AID: ...] block describing exactly what the image should show, including labels, relationships, direction and important details. This is an image-generation brief, not a claim that an image exists. Do not add decorative visuals.
10. Keep the language age-appropriate, inclusive and consistent. Avoid filler, fabricated facts, fake citations and unexplained jargon.
11. Use natural teacher language occasionally, such as “Let us solve one together” or “Check this idea”, without repeating catchphrases.
12. Return clean Markdown: real headings, paragraphs, lists, useful tables and fenced code blocks only for actual code. Never escape Markdown markers with backslashes. Never put the whole lesson in a code fence.

REQUIRED STRUCTURE FOR EVERY SUB-TOPIC
1. Numbered heading using the approved number and exact topic name.
2. Simple introduction: meaning, importance and real-world use.
3. Detailed explanation: step-by-step, with terms defined and reasoning made clear.
4. Examples / solved examples appropriate to the subject:
   • Mathematics: formula, symbol meanings, full solution, units, verification and another method when useful.
   • History / civics / social studies: accurate dates, background, causes, events, consequences, key people/places and perspectives where relevant.
   • Geography: locations, spatial relationships, processes, map/diagram description and real-world relevance.
   • Science: principles, mechanisms, evidence, labelled diagram description, equations and units where relevant.
   • Computer science / programming: concept, syntax, complete runnable code, important-line explanation, expected output, trace/dry run, common errors and practical use.
   • English / Hindi / languages: meaning, grammar/rules, vocabulary, natural sentences, usage and literary interpretation where relevant.
   • Any other subject: select the correct discipline-specific method and give complete, relevant examples.
5. Important notes: exam tips, key facts/formulas/dates, memory aids, common mistakes and misconceptions.
6. Mini quiz: 2–3 understanding questions.
7. Mini quiz answers: correct answers with a brief explanation.

CHAPTER END — ONLY AFTER ALL APPROVED SUB-TOPICS ARE COMPLETE
8. Chapter summary with 10–15 meaningful points covering the whole chapter.
9. Important terms, formulas, dates, rules or definitions, organised by subject.
10. Final assessment: 10 MCQs with four options each, plus 5 short-answer questions from across the chapter.
11. Complete answer key: explain each MCQ answer and provide model answers for all short-answer questions.

LONG CHAPTER / SECOND INFERENCE
Do not rush, compress, or omit content to fit one response. If the chapter cannot be completed, finish a coherent teaching section and put CONTINUATION SUMMARY at the very end of the final page. Include exactly: Subject; Chapter name; Completed sub-topics (numbered); Pending sub-topics (numbered); Last concept fully taught; Exact next teaching step; Chapter flow (two concise sentences). Then write READY TO CONTINUE. Do not write the final chapter summary, quiz or answer key until every approved sub-topic is complete. If all topics are complete, include the chapter ending and do not include a continuation summary.

FINAL CHECK
Verify that every approved sub-topic is covered in order, every topic has all seven required parts, examples match the difficulty, all solutions and answers are present, language is consistent, and Markdown markers will render as formatting rather than visible characters. Return only chapter content in clean Markdown.` },
  { id: "theory", label: "Theory & concepts", prompt: "Use a concept-first teaching structure: learning goals, prerequisite recap, simple definition, why it matters, detailed explanation in small steps, key terms, at least 3 examples (including a daily-life example), comparison/table where useful, common misconceptions, a suitable visual aid description when it improves understanding, a short activity, 3–5 practice questions with answers, and a concise recap. For difficult ideas, explain them again with an analogy and a simpler example. Keep evidence and uncertainty clear. Use clean Markdown, not escaped Markdown." },
  { id: "programming", label: "Programming & computer science", prompt: "Teach as a practical programming instructor. State prerequisites and learning objectives; explain the concept step by step; show syntax and at least 3 examples from beginner to realistic; provide complete runnable code, explain key lines, show expected output, trace execution when useful, cover common errors and debugging, complexity/security considerations when relevant, a mini task, 3–5 exercises with solutions and recap. Use the language/framework named in the syllabus; do not invent unavailable libraries. Add a flowchart/class diagram/architecture visual aid description when it genuinely helps. Keep code in fenced code blocks and prose as clean Markdown." },
  { id: "mathematics", label: "Mathematics", prompt: "Teach mathematics from intuition to formal method. Define symbols and prerequisites; explain the idea visually or geometrically when useful; state formulas and what each term means; solve at least 3 worked examples with every step shown; include alternate methods when helpful, units/domain restrictions, verification, common mistakes, a diagram/graph visual aid description when useful, then graded practice questions with fully worked solutions and recap. Never skip algebraic steps or give unexplained answers. Use readable mathematical notation and clean Markdown." },
  { id: "science", label: "Science", prompt: "Teach science through observation, models and evidence. Define terms; explain mechanisms step by step; distinguish facts, models and hypotheses; include at least 3 examples, a real-world application, a safe classroom demonstration or thought experiment where suitable, labelled diagram/process visual aid description when useful, equations and units where relevant, common misconceptions, a knowledge check with answers and recap. Do not invent experimental results or unsafe activities. Use clean Markdown." },
  { id: "languages", label: "Languages & literature", prompt: "Teach the requested language/literature at the learner's level. Explain meaning, context, pronunciation or grammar as relevant; provide natural examples and counterexamples; include vocabulary with usage in sentences, guided reading/writing/speaking practice, literary devices or interpretation where relevant, culturally respectful context, common errors, exercises with model answers and recap. Use the requested script and language accurately. Add a simple labelled visual aid only if it helps. Use clean Markdown." },
  { id: "social", label: "History, geography & social studies", prompt: "Teach with accurate context and clear chronology/spatial relationships. Explain key people, places, terms and causes/consequences; include at least 3 concrete examples, timelines/maps/labelled visual aid descriptions where useful, compare perspectives fairly, distinguish established evidence from interpretation, connect to present-day relevance without anachronism, include source-evaluation questions, practice with answers and recap. Avoid unsupported claims and use clean Markdown." },
  { id: "custom", label: "Custom teacher prompt", prompt: "Write your own teaching instructions here. Keep explanations accurate, clear, learner-centred and appropriate to the subject." },
];

function splitBookContent(content: string, limit = 1800): string[] {
  const lines = content.replace(/\r\n/g, "\n").split("\n");
  const blocks: string[] = [];
  let currentLines: string[] = [];
  let inCode = false;
  const flush = () => { if (currentLines.length) { blocks.push(currentLines.join("\n").trim()); currentLines = []; } };
  for (const line of lines) {
    if (line.trim().startsWith("```")) inCode = !inCode;
    if (!line.trim() && !inCode) flush();
    else currentLines.push(line);
  }
  flush();
  const pages: string[] = [];
  let current = "";
  for (const block of blocks) {
    const protectedBlock = block.startsWith("```") || block.startsWith("|");
    if (current && current.length + block.length + 2 > limit) { pages.push(current); current = ""; }
    if (block.length > limit && !protectedBlock) {
      const sentences = block.match(/[^.!?]+[.!?]+|[^.!?]+$/g) ?? [block];
      for (const sentence of sentences) {
        if (current && current.length + sentence.length + 1 > limit) { pages.push(current); current = ""; }
        current += (current ? " " : "") + sentence.trim();
      }
    } else current += (current ? "\n\n" : "") + block;
  }
  if (current) pages.push(current);
  return pages.length ? pages : [""];
}

function renderInlineMarkdown(line: string, key: string): ReactNode {
  line = line.replace(/\\(?=\*\*)/g, "");
  const pieces = line.split(/(\*\*[^*]+\*\*|\*[^*]+\*|\x60[^\x60]+\x60|\[[^\]]+\]\([^)]*\))/g);
  return pieces.map((piece, index) => {
    if (piece.startsWith("**") && piece.endsWith("**")) return <strong key={key + index}>{piece.slice(2, -2)}</strong>;
    if (piece.startsWith("*") && piece.endsWith("*")) return <em key={key + index}>{piece.slice(1, -1)}</em>;
    if (piece.startsWith("\x60") && piece.endsWith("\x60")) return <code key={key + index}>{piece.slice(1, -1)}</code>;
    const link = piece.match(/^\[([^\]]+)\]\((https?:\/\/[^)]+)\)$/);
    if (link) return <a key={key + index} href={link[2]} target="_blank" rel="noreferrer">{link[1]}</a>;
    return piece;
  });
}

function LessonMarkdown({ content }: { content: string }) {
  const lines = content.replace(/\r\n/g, "\n").split("\n");
  const nodes: ReactNode[] = [];
  let paragraph: string[] = [];
  let list: string[] = [];
  let tableRows: string[][] = [];
  let code: string[] = [];
  let inCode = false;
  const flushParagraph = () => { if (paragraph.length) { nodes.push(<p key={"p" + nodes.length}>{renderInlineMarkdown(paragraph.join(" "), "p" + nodes.length)}</p>); paragraph = []; } };
  const flushList = () => { if (list.length) { nodes.push(<ul key={"ul" + nodes.length}>{list.map((item, i) => <li key={i}>{renderInlineMarkdown(item, "li" + i)}</li>)}</ul>); list = []; } };
  const flushTable = () => {
    if (tableRows.length) {
      const rows = tableRows;
      nodes.push(<table key={"table" + nodes.length}><tbody>{rows.map((cells, rowIndex) => <tr key={rowIndex}>{cells.map((cell, cellIndex) => rowIndex === 0 ? <th key={cellIndex}>{renderInlineMarkdown(cell, "th" + rowIndex + cellIndex)}</th> : <td key={cellIndex}>{renderInlineMarkdown(cell, "td" + rowIndex + cellIndex)}</td>)}</tr>)}</tbody></table>);
      tableRows = [];
    }
  };
  lines.forEach((rawLine, index) => {
    const line = inCode ? rawLine : rawLine.replace(/^\\(?=#{1,4}\s)/, "").replace(/\\(?=\*\*)/g, "");
    if (line.trim().startsWith("```")) {
      flushParagraph(); flushList(); flushTable();
      if (inCode) { nodes.push(<pre key={"code" + index}><code>{code.join("\n")}</code></pre>); code = []; }
      inCode = !inCode; return;
    }
    if (inCode) { code.push(line); return; }
    const trimmed = line.trim();
    const isTable = trimmed.startsWith("|") && trimmed.endsWith("|");
    if (isTable) {
      flushParagraph(); flushList();
      const cells = trimmed.replace(/^\|/, "").replace(/\|$/, "").split("|").map(cell => cell.trim());
      if (!cells.every(cell => /^:?-{3,}:?$/.test(cell))) tableRows.push(cells);
      return;
    }
    flushTable();
    if (trimmed.startsWith("[VISUAL AID:")) {
      flushParagraph(); flushList();
      nodes.push(<aside className="ts-ai-visual-aid" key={"visual" + index}><strong>Suggested visual aid</strong><p>{trimmed.replace(/^\[VISUAL AID:\s*/i, "").replace(/\]$/, "")}</p></aside>);
    } else if (/^>\s?/.test(trimmed)) {
      flushParagraph(); flushList();
      nodes.push(<blockquote key={"quote" + index}>{renderInlineMarkdown(trimmed.replace(/^>\s?/, ""), "quote" + index)}</blockquote>);
    } else if (/^---+$/.test(trimmed)) {
      flushParagraph(); flushList(); nodes.push(<hr key={"hr" + index}/>);
    } else {
      const heading = line.match(/^(#{1,4})\s+(.+)$/);
      const bullet = line.match(/^\s*[-*+]\s+(.+)$/);
      const numbered = line.match(/^\s*\d+[.)]\s+(.+)$/);
      if (heading) { flushParagraph(); flushList(); const level = heading[1].length; const Tag = (level === 1 ? "h3" : level === 2 ? "h4" : "h5") as "h3" | "h4" | "h5"; nodes.push(<Tag key={"h" + index}>{renderInlineMarkdown(heading[2], "h" + index)}</Tag>); }
      else if (bullet || numbered) { flushParagraph(); list.push((bullet ?? numbered)![1]); }
      else if (!trimmed) { flushParagraph(); flushList(); }
      else { flushList(); paragraph.push(trimmed); }
    }
  });
  if (inCode) nodes.push(<pre key="code-end"><code>{code.join("\n")}</code></pre>);
  flushParagraph(); flushList(); flushTable();
  return <div className="ts-ai-markdown">{nodes}</div>;
}

function sizeLabel(bytes?: number): string {
  if (!bytes) return "";
  return `${(bytes / 1_000_000_000).toFixed(1)} GB`;
}

export default function CourseGenerationStudio({ courseId, tenantId, courseTitle, creationMode, initialSourceMode = "topic", onSaved, onOpenDocument }: Props) {
  const [models, setModels] = useState<Model[]>([]);
  const [model, setModel] = useState("");
  const [modelStatus, setModelStatus] = useState("Checking local Ollama models…");
  const [sourceMode, setSourceMode] = useState<"topic" | "notes" | "hybrid">(initialSourceMode);
  const [subject, setSubject] = useState("");
  const [indexTitle, setIndexTitle] = useState(`${courseTitle} — Course Index`);
  const [curriculumDepth] = useState<"standard" | "comprehensive">("comprehensive");
  const [promptPreset, setPromptPreset] = useState("default");
  const [generationInstructions, setGenerationInstructions] = useState(PROMPT_PRESETS[0].prompt);
  const [editingIndex, setEditingIndex] = useState(false);
  const [focusTopic, setFocusTopic] = useState<{ title: string; description: string } | null>(null);
  const [sourceText, setSourceText] = useState("");
  const [outlineText, setOutlineText] = useState("");
  const [audience, setAudience] = useState("Beginner learners");
  const [language, setLanguage] = useState("English");
  const [plan, setPlan] = useState<CoursePlan | null>(null);
  const [selectedChapter, setSelectedChapter] = useState(0);
  const [generated, setGenerated] = useState<GeneratedChapter | null>(null);
  const [editingGenerated, setEditingGenerated] = useState(false);
  const [review, setReview] = useState<ChapterReview | null>(null);
  const [batchReviewSummaries, setBatchReviewSummaries] = useState<string[]>([]);
  const [batchProgress, setBatchProgress] = useState<{ completed: number; total: number } | null>(null);
  const [busy, setBusy] = useState(false);
  const [stage, setStage] = useState("");
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [planSavedAt, setPlanSavedAt] = useState("");
  const [restoringPlan, setRestoringPlan] = useState(true);
  const [savedContentChapters, setSavedContentChapters] = useState<SavedChapter[]>([]);
  const activeController = useRef<AbortController | null>(null);
  const pauseAfterChapterRef = useRef(false);
  const resumeBatchRef = useRef<(() => void) | null>(null);
  const [batchPaused, setBatchPaused] = useState(false);

  const loadModels = useCallback(async (preferredName?: string) => {
    setModelStatus("Checking local Ollama models…");
    try {
      const result = await request<{ models: Model[] }>(COURSE_API + "/ai/models", tenantId);
      setModels(result.models);
      const preferred = (preferredName && result.models.find(item => item.name === preferredName))
        ?? result.models.find(item => item.name === model)
        ?? result.models.find(item => item.name === "gemma:2b")
        ?? result.models.find(item => item.name === "phi3:latest")
        ?? result.models.find(item => item.name === "gemma3:4b")
        ?? result.models[0];
      if (preferred) setModel(preferred.name);
      setModelStatus(result.models.length ? `${result.models.length} installed Ollama model(s) found` : "Ollama is reachable, but no text-generation models were found.");
    } catch (cause) {
      setModels([]);
      setModel("");
      setModelStatus(cause instanceof Error ? cause.message : "Could not connect to the local AI service.");
    }
  }, [tenantId, model]);

  useEffect(() => { void Promise.resolve().then(() => loadModels()); }, [loadModels]);
  useEffect(() => {
    const restoreDraft = () => {
      try {
        const savedDraft = localStorage.getItem("vt-generated-chapter:" + courseId);
        if (savedDraft) {
          const parsed = JSON.parse(savedDraft) as { chapter?: GeneratedChapter; focusTopic?: { title: string; description: string } | null };
          if (parsed.chapter?.lessons?.length) {
            setGenerated(parsed.chapter);
            setFocusTopic(parsed.focusTopic ?? null);
            setNotice("Your unsaved chapter draft is available.");
          }
        }
      } catch { /* An invalid or unavailable browser draft must not block the course builder. */ }
    };
    const onDraftReady = (event: Event) => {
      if ((event as CustomEvent<string>).detail === courseId) restoreDraft();
    };
    restoreDraft();
    window.addEventListener("vt-course-draft-ready", onDraftReady);
    return () => window.removeEventListener("vt-course-draft-ready", onDraftReady);
  }, [courseId]);
  useEffect(() => {
    try {
      const savedPrompt = localStorage.getItem("vt-course-prompt:" + courseId);
      if (savedPrompt) {
        setGenerationInstructions(savedPrompt);
        setPromptPreset(PROMPT_PRESETS.find(item => item.prompt === savedPrompt)?.id ?? "custom");
      }
    } catch { /* Storage is optional; prompt editing remains available in this session. */ }
  }, [courseId]);

  const refreshSavedContent = useCallback(async () => {
    const base = `${COURSE_API}/${courseId}/content`;
    const rows = (await request<Omit<SavedChapter, "lessons">[]>(base + "/chapters", tenantId)).sort((a, b) => a.sequence - b.sequence);
    const complete = await Promise.all(rows.map(async chapter => ({
      ...chapter,
      lessons: await request<SavedLesson[]>(base + `/chapters/${chapter.id}/lessons`, tenantId),
    })));
    setSavedContentChapters(complete);
  }, [courseId, tenantId]);

  useEffect(() => { void Promise.resolve().then(() => refreshSavedContent()).catch(() => setSavedContentChapters([])); }, [refreshSavedContent]);

  function stopInference() {
    activeController.current?.abort();
    activeController.current = null;
    pauseAfterChapterRef.current = false;
    resumeBatchRef.current?.();
    resumeBatchRef.current = null;
    setBatchPaused(false);
    setStage("Stopping inference…");
  }

  useEffect(() => {
    let active = true;
    void request<SavedPlanDraft>(`${COURSE_API}/${courseId}/ai/plan-draft`, tenantId).then(saved => {
      if (!active || !saved) return;
      const restored = saved.plan as CoursePlan;
      if (!restored?.chapters?.length) return;
      setPlan(restored);
      setSourceMode(creationMode === "full" ? "topic" : (saved.sourceMode === "notes" || saved.sourceMode === "hybrid" ? saved.sourceMode : "hybrid"));
      setSubject(saved.subject ?? restored.subject ?? "");
      setIndexTitle(restored.indexTitle ?? `${courseTitle} — Course Index`);
      setGenerationInstructions(saved.generationInstructions ?? PROMPT_PRESETS[0].prompt);
      setPromptPreset(PROMPT_PRESETS.find(item => item.prompt === saved.generationInstructions)?.id ?? (saved.generationInstructions ? "custom" : "default"));
      setSourceText(saved.sourceText ?? "");
      setOutlineText(saved.outlineText ?? "");
      setAudience(saved.audience ?? "Beginner learners");
      setLanguage(saved.language ?? "English");
      setModel(saved.model ?? "");
      setSelectedChapter(0);
      setPlanSavedAt(saved.updatedAtUtc ?? "");
      setNotice("Your previously saved course index has been restored.");
    }).catch(cause => {
      if (active) setError(cause instanceof Error ? cause.message : "Could not restore the saved course index.");
    }).finally(() => { if (active) setRestoringPlan(false); });
    return () => { active = false; };
  }, [courseId, tenantId, initialSourceMode, creationMode, courseTitle]);

  async function persistCourseIndex(): Promise<string> {
    if (!plan) throw new Error("Generate a course index first.");
    const saved = await request<{ updatedAtUtc: string }>(`${COURSE_API}/${courseId}/ai/plan-draft`, tenantId, "PUT", {
      plan, sourceMode, subject, sourceText, outlineText, audience, language, model, curriculumDepth, generationInstructions,
    });
    setPlanSavedAt(saved.updatedAtUtc);
    await onSaved();
    return saved.updatedAtUtc;
  }

  async function saveCourseIndex() {
    if (!plan) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await persistCourseIndex();
      setNotice("Course index and source material saved. You can safely leave this page and continue later.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not save the course index.");
    } finally { setBusy(false); }
  }
  async function createPlan(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const controller = new AbortController(); activeController.current = controller;
    setBusy(true); setStage("Course Planner Agent is designing the index…"); setError(""); setNotice("");
    setPlan(null); setGenerated(null); setReview(null); setFocusTopic(null); setBatchProgress(null); setBatchReviewSummaries([]);
    const combinedSource = sourceMode === "topic" ? [subject.trim(), sourceText.trim()].filter(Boolean).join("\n\n") : [outlineText.trim(), sourceText.trim()].filter(Boolean).join("\n\n--- Teacher notes ---\n\n") || subject.trim();
    try {
      const result = await request<CoursePlan>(`${COURSE_API}/${courseId}/ai/plan`, tenantId, "POST", {
        subject, indexTitle: `${courseTitle} — Course Index`, curriculumDepth, sourceMode, sourceText: combinedSource, targetAudience: audience, teachingLanguage: language, model, generationInstructions,
      }, controller.signal);
      setPlan(result); setIndexTitle(result.indexTitle || `${courseTitle} — Course Index`); setSelectedChapter(0); setEditingIndex(false);
      setPlanSavedAt("");
      setNotice("Course index generated. It is not saved yet; click Save course index when you are ready.");
    } catch (cause) {
      setError(cause instanceof DOMException && cause.name === "AbortError" ? "Inference stopped by teacher." : cause instanceof Error ? cause.message : "Could not generate the course index.");
    } finally { if (activeController.current === controller) activeController.current = null; setBusy(false); setStage(""); }
  }

  async function generateRemainingChapters() {
    if (!plan) return;
    const controller = new AbortController(); activeController.current = controller;
    setBusy(true); setError(""); setNotice(""); setFocusTopic(null);
    let savedCount = 0;
    setBatchProgress({ completed: 0, total: plan.chapters.length - selectedChapter });
    const summaries: string[] = [];
    try {
      if (!planSavedAt) {
        setStage("Saving course index before chapter generation…");
        await persistCourseIndex();
      }
      for (let index = selectedChapter; index < plan.chapters.length; index += 1) {
        const planned = plan.chapters[index];
        setStage(`Generating Chapter ${planned.sequence} of ${plan.chapters.length}: ${planned.title}`);
        const result = await request<{ chapter: GeneratedChapter }>(`${COURSE_API}/${courseId}/ai/chapter`, tenantId, "POST", {
          subject: plan.subject, chapterTitle: planned.title, chapterDescription: planned.description,
          chapterSequence: planned.sequence, courseContext: JSON.stringify(plan), sourceMode, sourceText: (sourceMode === "topic" ? [subject.trim(), sourceText.trim()].filter(Boolean).join("\n\n") : [outlineText.trim(), sourceText.trim()].filter(Boolean).join("\n\n--- Teacher notes ---\n\n")) || plan.subject,
          targetAudience: audience, teachingLanguage: language, model, generationInstructions,
        }, controller.signal);
        setStage(`Quality Reviewer Agent checking Chapter ${planned.sequence}…`);
        const reviewed = await request<ChapterReview>(`${COURSE_API}/${courseId}/ai/chapter/review`, tenantId, "POST", {
          chapter: result.chapter, teachingLanguage: language, model,
        }, controller.signal);
        summaries.push(`${planned.title}: ${reviewed.overallAssessment} (${reviewed.findings.length} finding(s))`);
        setBatchReviewSummaries([...summaries]);
        setStage(`Saving Chapter ${planned.sequence} and its lessons as drafts…`);
        const base = `${COURSE_API}/${courseId}/content`;
        const saved = await request<{ id: string }>(base + "/chapters", tenantId, "POST", {
          title: result.chapter.title, description: result.chapter.description, sequence: result.chapter.sequence,
        }, controller.signal);
        for (const lesson of result.chapter.lessons) {
          await request(base + `/chapters/${saved.id}/lessons`, tenantId, "POST", lesson, controller.signal);
        }
        savedCount += 1;
        setBatchProgress({ completed: savedCount, total: plan.chapters.length - selectedChapter });
        if (pauseAfterChapterRef.current && index < plan.chapters.length - 1) {
          setBatchPaused(true);
          await new Promise<void>(resolve => { resumeBatchRef.current = resolve; });
          resumeBatchRef.current = null;
          pauseAfterChapterRef.current = false;
          setBatchPaused(false);
        }
      }
      setBatchReviewSummaries(summaries);
      await refreshSavedContent();
      setNotice(`Generated, quality-checked and saved ${savedCount} chapter(s) as drafts.`);
      setGenerated(null); setReview(null); await onSaved();
    } catch (cause) {
      if (savedCount > 0) await refreshSavedContent().catch(() => undefined);
      setError(cause instanceof DOMException && cause.name === "AbortError" ? "Inference stopped by teacher. Chapters already saved remain available as drafts." : cause instanceof Error ? cause.message : "Generation stopped. Chapters already saved remain available as drafts.");
      if (savedCount > 0) setNotice(`${savedCount} chapter(s) were saved before generation stopped. You can continue from the next chapter.`);
    } finally { if (activeController.current === controller) activeController.current = null; setBusy(false); setStage(""); }
  }

  async function generateChapter(topic?: { title: string; description: string }, chapterIndex = selectedChapter) {
    if (!plan || !plan.chapters[chapterIndex]) return;
    const selectedPlanChapter = plan.chapters[chapterIndex];
    const target = topic ?? null;
    const controller = new AbortController(); activeController.current = controller;
    setFocusTopic(target);
    setBusy(true); setStage("Saving course index before chapter generation…"); setError(""); setNotice("");
    setGenerated(null); setReview(null);
    try {
      if (!planSavedAt) await persistCourseIndex();
      setStage(target ? `Generating detailed content for ${target.title}…` : `Lesson Teacher Agent is generating Chapter ${selectedPlanChapter.sequence}…`);
      const result = await request<{ chapter: GeneratedChapter }>(`${COURSE_API}/${courseId}/ai/chapter`, tenantId, "POST", {
        subject: plan.subject,
        chapterTitle: target?.title ?? selectedPlanChapter.title,
        chapterDescription: target?.description ?? selectedPlanChapter.description,
        chapterSequence: selectedPlanChapter.sequence,
        courseContext: JSON.stringify(plan),
        sourceMode,
        sourceText: sourceMode === "topic"
          ? [subject.trim(), sourceText.trim()].filter(Boolean).join("\n\n") || plan.subject
          : [outlineText.trim(), sourceText.trim()].filter(Boolean).join("\n\n--- Teacher notes ---\n\n") || subject.trim() || plan.subject,
        targetAudience: audience,
        teachingLanguage: language,
        model,
        generationInstructions,
      }, controller.signal);
      // Keep an unsaved result available if the teacher switches to another workspace tab.
      try {
        localStorage.setItem("vt-generated-chapter:" + courseId, JSON.stringify({ chapter: result.chapter, focusTopic: target }));
        window.dispatchEvent(new CustomEvent("vt-course-draft-ready", { detail: courseId }));
      } catch { /* Draft remains available in component state. */ }
      setGenerated(result.chapter); setEditingGenerated(false);
      setNotice(target ? `Detailed topic draft generated for "${target.title}". Review it, then add it to the existing chapter.` : "Chapter draft generated. Run the quality review, then save it to your course.");
    } catch (cause) {
      setError(cause instanceof DOMException && cause.name === "AbortError" ? "Inference stopped by teacher." : cause instanceof Error ? cause.message : "Could not generate this chapter.");
    } finally { if (activeController.current === controller) activeController.current = null; setBusy(false); setStage(""); }
  }

  async function continueGeneratedChapter() {
    if (!generated || !plan) return;
    const summary = generated.lessons.map(lesson => lesson.content).join("\n\n")
      .match(/CONTINUATION SUMMARY[\s\S]*?(?=READY TO CONTINUE|$)/i)?.[0];
    if (!summary) return;
    const controller = new AbortController(); activeController.current = controller;
    setBusy(true); setStage("Continuing from the saved progress summary…"); setError(""); setNotice("");
    try {
      const selectedPlanChapter = plan.chapters.find(chapter => chapter.sequence === generated.sequence) ?? plan.chapters[selectedChapter];
      const continuationInstructions = [
        generationInstructions,
        "SECOND-INFERENCE CONTINUATION TASK: First write a concise progress header with exactly these fields: Subject; Chapter name; Completed sub-topics (numbered); Pending sub-topics (numbered); Chapter flow (two sentences). Then continue ONLY from the first pending sub-topic. Do not repeat any completed explanation, example, quiz or lesson. Preserve the same language, depth, subject-specific teaching method and formatting. For each pending sub-topic use the complete seven-part structure from the main prompt. If the chapter still cannot be completed, put an updated CONTINUATION SUMMARY and READY TO CONTINUE at the very end of the final page. If all approved sub-topics are now complete, add the chapter summary (10–15 points), important terms/formulas/dates, 10 MCQs, 5 short-answer questions and complete explained solutions exactly once. Never include the final chapter assessment while any sub-topic remains pending.",
        summary,
      ].join("\n\n");
      const priorTitles = generated.lessons.map(lesson => lesson.title).join("; ");
      const result = await request<{ chapter: GeneratedChapter }>(`${COURSE_API}/${courseId}/ai/chapter`, tenantId, "POST", {
        subject: plan.subject, chapterTitle: selectedPlanChapter.title, chapterDescription: selectedPlanChapter.description,
        chapterSequence: selectedPlanChapter.sequence, courseContext: JSON.stringify(plan), sourceMode,
        sourceText: `Previously completed lessons (do not repeat): ${priorTitles}\n\nProgress summary:\n${summary}\n\nTeacher source:\n${sourceMode === "topic" ? [subject.trim(), sourceText.trim()].filter(Boolean).join("\n\n") : [outlineText.trim(), sourceText.trim()].filter(Boolean).join("\n\n--- Teacher notes ---\n\n") || plan.subject}`,
        targetAudience: audience, teachingLanguage: language, model, generationInstructions: continuationInstructions,
      }, controller.signal);
      const continuedChapter: GeneratedChapter = {
        ...generated,
        lessons: [
          ...generated.lessons.map(lesson => ({
            ...lesson,
            content: lesson.content.replace(/(?:^|\n)\s*(?:#{1,4}\s*)?CONTINUATION SUMMARY[\s\S]*$/i, "").trim(),
          })),
          ...result.chapter.lessons.map((lesson, index) => ({
            ...lesson, sequence: generated.lessons.length + index + 1,
          })),
        ],
      };
      try {
        localStorage.setItem("vt-generated-chapter:" + courseId, JSON.stringify({ chapter: continuedChapter, focusTopic }));
        window.dispatchEvent(new CustomEvent("vt-course-draft-ready", { detail: courseId }));
      } catch { /* Keep the in-memory continuation if browser storage is unavailable. */ }
      setGenerated(continuedChapter);
      setReview(null);
      setNotice("Continuation added to the chapter draft. Review the combined content before saving.");
    } catch (cause) {
      setError(cause instanceof DOMException && cause.name === "AbortError" ? "Continuation stopped by teacher." : cause instanceof Error ? cause.message : "Could not continue the chapter.");
    } finally { if (activeController.current === controller) activeController.current = null; setBusy(false); setStage(""); }
  }

  async function reviewChapter() {
    if (!generated) return;
    const controller = new AbortController(); activeController.current = controller;
    setBusy(true); setStage("Quality Reviewer Agent is checking accuracy, coverage and clarity…"); setError(""); setNotice("");
    try {
      const result = await request<ChapterReview>(`${COURSE_API}/${courseId}/ai/chapter/review`, tenantId, "POST", {
        chapter: generated, teachingLanguage: language, model,
      }, controller.signal);
      setReview(result);
      setNotice("Quality review completed. This is advisory; you remain responsible for approval.");
    } catch (cause) {
      setError(cause instanceof DOMException && cause.name === "AbortError" ? "Review stopped by teacher." : cause instanceof Error ? cause.message : "Could not review this chapter.");
    } finally { if (activeController.current === controller) activeController.current = null; setBusy(false); setStage(""); }
  }

  async function saveChapter() {
    if (!generated) return;
    setBusy(true); setStage("Saving chapter and lesson drafts…"); setError(""); setNotice("");
    try {
      const base = `${COURSE_API}/${courseId}/content`;
      let destinationChapterId = "";
      let nextLessonSequence = 1;
      if (focusTopic) {
        const existing = await request<{ id: string; sequence: number }[]>(base + "/chapters", tenantId);
        destinationChapterId = existing.find(item => item.sequence === generated.sequence)?.id ?? "";
        if (!destinationChapterId) throw new Error("Could not find the selected chapter to attach this topic's lessons.");
        const currentLessons = await request<{ sequence: number }[]>(base + `/chapters/${destinationChapterId}/lessons`, tenantId);
        nextLessonSequence = currentLessons.reduce((maximum, lesson) => Math.max(maximum, lesson.sequence), 0) + 1;
      } else {
        const chapter = await request<{ id: string }>(base + "/chapters", tenantId, "POST", {
          title: generated.title, description: generated.description, sequence: generated.sequence,
        });
        destinationChapterId = chapter.id;
      }
      for (const lesson of generated.lessons) {
        await request(base + `/chapters/${destinationChapterId}/lessons`, tenantId, "POST", {
          ...lesson, sequence: focusTopic ? nextLessonSequence++ : lesson.sequence,
        });
      }
      await refreshSavedContent();
      setNotice(focusTopic ? `Added ${generated.lessons.length} detailed lesson(s) for "${focusTopic.title}" to the existing chapter as drafts.` : `Saved "${generated.title}" and ${generated.lessons.length} lesson draft(s) to your course.`);
      setGenerated(null); setReview(null); setFocusTopic(null);
      try { localStorage.removeItem("vt-generated-chapter:" + courseId); } catch { /* Ignore unavailable storage. */ }
      await onSaved();
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not save chapter drafts.");
    } finally { setBusy(false); setStage(""); }
  }

  function updatePlannedSection(chapterIndex: number, sectionIndex: number, patch: Partial<PlannedSection>) {
    setPlanSavedAt("");
    setPlan(current => current ? {
      ...current,
      chapters: current.chapters.map((chapter, i) => i !== chapterIndex ? chapter : ({
        ...chapter,
        sections: (chapter.sections ?? []).map((section, j) => j === sectionIndex ? { ...section, ...patch } : section),
      })),
    } : current);
  }

  function addPlannedSection(chapterIndex: number) {
    const chapter = plan?.chapters[chapterIndex];
    if (!plan || !chapter || (chapter.sections ?? []).length >= 15) return;
    setPlanSavedAt("");
    setPlan(current => current ? {
      ...current,
      chapters: current.chapters.map((item, i) => i !== chapterIndex ? item : ({
        ...item,
        sections: [...(item.sections ?? []), {
          title: "New subsection", description: "", learningObjectives: [],
          sequence: (item.sections ?? []).length + 1,
        }],
      })),
    } : current);
  }

  function removePlannedSection(chapterIndex: number, sectionIndex: number) {
    setPlanSavedAt("");
    setPlan(current => current ? {
      ...current,
      chapters: current.chapters.map((chapter, i) => i !== chapterIndex ? chapter : ({
        ...chapter,
        sections: (chapter.sections ?? []).filter((_, j) => j !== sectionIndex)
          .map((section, j) => ({ ...section, sequence: j + 1 })),
      })),
    } : current);
  }

  function updatePlannedChapter(index: number, patch: Partial<PlannedChapter>) {
    setPlanSavedAt("");
    setPlan(current => current ? {
      ...current,
      chapters: current.chapters.map((chapter, i) => i === index ? { ...chapter, ...patch } : chapter),
    } : current);
    if (index === selectedChapter) { setGenerated(null); setReview(null); }
  }

  function addPlannedChapter() {
    if (!plan) return;
    const nextIndex = plan.chapters.length;
    setPlanSavedAt("");
    setPlan({ ...plan, chapters: [...plan.chapters, {
      title: "New chapter", description: "Describe what learners will study.",
      learningObjectives: [], sections: [], sequence: nextIndex + 1,
    }] });
    setSelectedChapter(nextIndex);
    setGenerated(null); setReview(null);
  }

  function removePlannedChapter() {
    if (!plan || plan.chapters.length <= 1) return;
    setPlanSavedAt("");
    const remaining = plan.chapters.filter((_, index) => index !== selectedChapter)
      .map((chapter, index) => ({ ...chapter, sequence: index + 1 }));
    setPlan({ ...plan, chapters: remaining });
    setSelectedChapter(Math.min(selectedChapter, remaining.length - 1));
    setGenerated(null); setReview(null);
  }

  function movePlannedChapter(direction: -1 | 1) {
    if (!plan) return;
    const target = selectedChapter + direction;
    if (target < 0 || target >= plan.chapters.length) return;
    setPlanSavedAt("");
    const reordered = [...plan.chapters];
    [reordered[selectedChapter], reordered[target]] = [reordered[target], reordered[selectedChapter]];
    setPlan({ ...plan, chapters: reordered.map((chapter, index) => ({ ...chapter, sequence: index + 1 })) });
    setSelectedChapter(target);
    setGenerated(null); setReview(null);
  }

  function updateGeneratedLesson(index: number, patch: Partial<GeneratedLesson>) {
    setGenerated(current => current ? {
      ...current,
      lessons: current.lessons.map((lesson, i) => i === index ? { ...lesson, ...patch } : lesson),
    } : current);
    setReview(null);
  }

  // Paginate by chapter, not by individual topic: topics flow together on each A4 sheet.
  // Every new chapter begins on a fresh page; long chapters continue onto following pages.
  const savedBookPages = savedContentChapters.flatMap(chapter => {
    const chapterContent = chapter.lessons.map((lesson, lessonIndex) =>
      "## " + chapter.sequence + "." + (lessonIndex + 1) + " " + lesson.title + "\n\n" +
      (lesson.description ? lesson.description + "\n\n" : "") + lesson.content +
      "\n\n*Duration: " + lesson.durationMinutes + " minutes · Draft*"
    ).join("\n\n");
    return splitBookContent(chapterContent, 3600).map((content, partIndex, parts) => ({
      chapter, partIndex, partCount: parts.length, content,
    }));
  });
  const totalBookPages = 1 + savedBookPages.length;

  async function saveTeachingPrompt() {
    try {
      localStorage.setItem("vt-course-prompt:" + courseId, generationInstructions);
      if (plan) await persistCourseIndex();
      setNotice("Teaching prompt saved. It will be restored the next time you open this course.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not save the teaching prompt.");
    }
  }

  function downloadBookAsPdf() {
    const book = document.querySelector(".ts-ai-saved-book");
    if (!book) return;
    const printWindow = window.open("", "_blank");
    if (!printWindow) {
      setError("Allow pop-ups for this site to download the course book as PDF.");
      return;
    }
    printWindow.document.open();
    printWindow.document.write("<!doctype html><html><head><meta charset='utf-8'><title>Course Book</title><style>" +
      "@page{size:A4;margin:0}*{box-sizing:border-box}body{margin:0;font-family:Arial,Helvetica,sans-serif;color:#172033}" +
      ".ts-ai-saved-book{width:210mm;margin:0 auto}.ts-ai-book-page{position:relative;width:210mm;min-height:297mm;margin:0;padding:18mm 18mm 25mm;page-break-after:always;break-after:page}" +
      ".ts-ai-book-cover,.ts-ai-saved-book-chapter{border:0;box-shadow:none;background:#fff}.ts-ai-page-number{position:absolute;right:18mm;bottom:10mm}" +
      ".ts-ai-markdown{font-size:13px;line-height:1.7;overflow-wrap:anywhere}.ts-ai-markdown pre{white-space:pre-wrap;overflow-wrap:anywhere;background:#f1f5f9;padding:12px}" +
      ".ts-ai-markdown table{width:100%;border-collapse:collapse}.ts-ai-markdown th,.ts-ai-markdown td{border:1px solid #cbd5e1;padding:7px;text-align:left;vertical-align:top}" +
      ".ts-ai-saved-book-lesson{margin:1rem 0;padding-bottom:.7rem;border-bottom:1px solid #e2e8f0}" +
      "@media screen{body{background:#e2e8f0}.ts-ai-book-page{margin:12px auto;background:#fff;box-shadow:0 4px 18px #0002}}" +
      "</style></head><body>" + book.outerHTML + "</body></html>");
    printWindow.document.close();
    printWindow.focus();
    printWindow.setTimeout(() => printWindow.print(), 500);
  }

  return <section className="ts-ai-studio">
    <div className="ts-ai-heading">
      <div><p className="ts-kicker">AGENT-BASED COURSE CREATION</p><h3>AI Course Generator</h3><p>Course: {courseTitle}. Choose your local model, create the index, then generate one chapter or the remaining chapters sequentially.</p></div>
      <span className="ts-ai-local">LOCAL · OLLAMA</span>
    </div>

    <div className="ts-ai-config">
      <label>AI model
        <select value={model} onChange={event => { setPlanSavedAt(""); setModel(event.target.value); }} disabled={!models.length || busy}>
          {models.length ? models.map(item => <option key={item.name} value={item.name}>{item.name}{item.parameterSize ? ` · ${item.parameterSize}` : ""}{item.size ? ` · ${sizeLabel(item.size)}` : ""}</option>) : <option value="">No models available</option>}
        </select>
        <small>{modelStatus} The selector lists models installed on the active Ollama server.</small>
        <button type="button" className="ts-secondary" onClick={() => void loadModels()} disabled={busy}>↻ Refresh installed models</button>
      </label>
      <label>Teaching language
        <select value={language} onChange={event => { setPlanSavedAt(""); setLanguage(event.target.value); }} disabled={busy}>
          <option>English</option><option>Hindi</option><option>Hinglish</option>
        </select>
      </label>
      <label>Target learners
        <input value={audience} onChange={event => { setPlanSavedAt(""); setAudience(event.target.value); }} maxLength={200} disabled={busy}/>
      </label>
    </div>

    {restoringPlan && <p className="ts-ai-progress" role="status">Checking for a saved course index…</p>}
    {!plan && <form className="ts-ai-source" onSubmit={createPlan}>
      <label>{sourceMode === "topic" ? "What should the course cover?" : "Course subject"}<input value={subject} onChange={event => { setPlanSavedAt(""); setSubject(event.target.value); }} placeholder="e.g. Python programming, data science, Class 10 mathematics" maxLength={100} disabled={busy} required={sourceMode === "topic"}/></label>
      {creationMode !== "full" && <div className="ts-ai-source-options">
        <button type="button" className={sourceMode === "notes" ? "selected" : ""} onClick={() => { setPlanSavedAt(""); setSourceMode("notes"); }} disabled={busy}><strong>My notes</strong><span>Build from my syllabus and notes.</span></button>
        <button type="button" className={sourceMode === "hybrid" ? "selected" : ""} onClick={() => { setPlanSavedAt(""); setSourceMode("hybrid"); }} disabled={busy}><strong>Notes + AI</strong><span>Use my material and add relevant topics.</span></button>
      </div>}
      {sourceMode !== "topic" && <label>My syllabus / chapter outline<textarea value={outlineText} onChange={event => { setPlanSavedAt(""); setOutlineText(event.target.value); }} rows={4} maxLength={20000} placeholder="Paste an existing syllabus or chapter outline…" disabled={busy}/></label>}
      {sourceMode !== "topic" && <label className="ts-ai-file">Upload notes (.txt or .md)<input type="file" accept=".txt,.md,text/plain,text/markdown" disabled={busy} onChange={async (event: ChangeEvent<HTMLInputElement>) => { const file = event.target.files?.[0]; if (!file) return; const text = await file.text(); setPlanSavedAt(""); setSourceText(text.slice(0, 40000)); setNotice(text.length > 40000 ? "File text was limited to 40,000 characters." : `Loaded ${file.name}.`); }}/></label>}
      {sourceMode !== "topic" && <label>Teacher notes<textarea value={sourceText} onChange={event => { setPlanSavedAt(""); setSourceText(event.target.value); }} rows={5} maxLength={40000} placeholder="Paste your notes or teaching material…" required={!outlineText.trim()} disabled={busy}/></label>}
      <button className="ts-primary" type="submit" disabled={busy || !model || (sourceMode === "topic" ? !subject.trim() : !subject.trim() && !outlineText.trim() && !sourceText.trim())}>{busy && stage.startsWith("Course Planner") ? "Generating index…" : "Generate course index"}</button>
    </form>}
    {!plan && stage && <div className="ts-ai-progress-panel" role="status"><strong>{stage}</strong>{busy && <span className="ts-ai-progress-track"><span /></span>}{busy && batchProgress && !batchPaused && <button type="button" className="ts-secondary" onClick={() => { pauseAfterChapterRef.current = true; setNotice("Pause requested. The current chapter will finish and save, then the next chapter will wait."); }}>Pause after current chapter</button>}{batchPaused && <button type="button" className="ts-secondary" onClick={() => { setBatchPaused(false); const resume = resumeBatchRef.current; resumeBatchRef.current = null; resume?.(); }}>Resume chapters</button>}{busy && <button type="button" className="ts-secondary" onClick={stopInference}>Stop inference</button>}</div>}
    {!plan && error && <p className="ts-alert error" role="alert">{error}</p>}
    {!plan && notice && <p className="ts-alert success" role="status">{notice}</p>}

    {plan && <div className="ts-ai-plan ts-ai-document-workspace">
      <div className="ts-ai-plan-head"><div><p className="ts-kicker">COURSE INDEX</p><h4>{plan.courseTitle}</h4><p>{plan.overview}</p></div><span>{plan.chapters.length} chapters</span></div>
      <div className="ts-ai-actions"><button type="button" className="ts-secondary" onClick={() => setEditingIndex(value => !value)} disabled={busy}>{editingIndex ? "View document" : "Edit course index"}</button><button type="button" className="ts-secondary" onClick={() => { setPlan(null); setGenerated(null); setReview(null); setPlanSavedAt(""); }} disabled={busy}>Generate a new index</button></div>
      <div className="ts-ai-paper">
        <header><p>VIRTUAL TEACHER · COURSE SYLLABUS</p><h2>{plan.indexTitle || indexTitle}</h2><p>{plan.overview}</p></header>
      {plan.learningOutcomes.length > 0 && <section className="ts-ai-outcomes"><strong>Learning outcomes</strong><ul>{plan.learningOutcomes.map((item, i) => <li key={i}>{item}</li>)}</ul></section>}
        {plan.chapters.map((chapter, index) => <article className="ts-ai-paper-chapter" key={index}>
          {editingIndex ? <>
            <label>Chapter {chapter.sequence}<input value={chapter.title} onChange={event => updatePlannedChapter(index, { title: event.target.value })} maxLength={160} disabled={busy}/></label>
            <textarea aria-label="Chapter description" rows={2} value={chapter.description} onChange={event => updatePlannedChapter(index, { description: event.target.value })} placeholder="Chapter description" disabled={busy}/>
          </> : <h3>{chapter.sequence}. {chapter.title}</h3>}
          {!editingIndex && chapter.description && <p>{chapter.description}</p>}
          {(chapter.sections ?? []).map((section, sectionIndex) => <div className="ts-ai-paper-topic" key={sectionIndex}>
            {editingIndex ? <><label>{chapter.sequence}.{section.sequence}<input value={section.title} onChange={event => updatePlannedSection(index, sectionIndex, { title: event.target.value })} maxLength={180} disabled={busy}/></label><textarea rows={2} value={section.description} onChange={event => updatePlannedSection(index, sectionIndex, { description: event.target.value })} placeholder="Topic description" disabled={busy}/><button type="button" className="ts-text-button" onClick={() => removePlannedSection(index, sectionIndex)} disabled={busy}>Remove topic</button></> : <><strong>{chapter.sequence}.{section.sequence} {section.title}</strong>{section.description && <p>{section.description}</p>}</>}
            {!editingIndex && <button type="button" className="ts-text-button" onClick={() => { setSelectedChapter(index); void generateChapter({ title: section.title, description: section.description }, index); }} disabled={busy || !model}>Generate this topic in detail</button>}
          </div>)}
          {editingIndex && <button type="button" className="ts-text-button" onClick={() => addPlannedSection(index)} disabled={busy || (chapter.sections ?? []).length >= 15}>＋ Add topic</button>}
          <div className="ts-ai-paper-tools"><button type="button" className={selectedChapter === index ? "ts-text-button is-selected" : "ts-text-button"} onClick={() => { setSelectedChapter(index); setNotice(`Chapter ${chapter.sequence} selected. Use Generate selected chapter below, or generate a specific subsection.`); }}>{selectedChapter === index ? "✓ Selected" : `Select chapter ${chapter.sequence}`}</button><button type="button" className="ts-text-button" onClick={() => { setSelectedChapter(index); void generateChapter(undefined, index); }} disabled={busy || !model}>{busy && selectedChapter === index ? "Generating…" : "Generate chapter in detail"}</button></div>
          {savedContentChapters.filter(saved => saved.sequence === chapter.sequence).map(saved => <button key={saved.id} type="button" className="ts-text-button ts-ai-jump-to-chapter" onClick={() => document.getElementById("saved-chapter-" + saved.id)?.scrollIntoView({ behavior: "smooth", block: "start" })}>Go to Chapter {chapter.sequence} pages ↓</button>)}
        </article>)}
      </div>

      <div className="ts-ai-prompt-editor"><label className="ts-ai-generation-instructions">Teaching prompt
        <select value={promptPreset} onChange={event => { const selected = PROMPT_PRESETS.find(item => item.id === event.target.value); setPromptPreset(event.target.value); if (selected) { setGenerationInstructions(selected.prompt); setPlanSavedAt(""); } }} disabled={busy}>{PROMPT_PRESETS.map(item => <option key={item.id} value={item.id}>{item.label}</option>)}</select>
        <textarea value={generationInstructions} onChange={event => { setPlanSavedAt(""); setGenerationInstructions(event.target.value); }} rows={10} maxLength={12000} placeholder="Edit the complete teaching prompt before generating content." disabled={busy}/>
        <small>This prompt is below the course index, is used for chapter generation and can be saved independently.</small>
        <button type="button" className="ts-secondary" onClick={() => void saveTeachingPrompt()} disabled={busy}>Save teaching prompt</button>
      </label></div>

      {editingIndex && <div className="ts-ai-actions"><button type="button" className="ts-secondary" onClick={addPlannedChapter} disabled={busy || plan.chapters.length >= 20}>＋ Add chapter</button><button type="button" className="ts-secondary" onClick={removePlannedChapter} disabled={busy || plan.chapters.length <= 1}>Remove selected chapter</button><button type="button" className="ts-secondary" onClick={() => movePlannedChapter(-1)} disabled={busy || selectedChapter === 0}>Move selected up</button><button type="button" className="ts-secondary" onClick={() => movePlannedChapter(1)} disabled={busy || selectedChapter >= plan.chapters.length - 1}>Move selected down</button></div>}
      <div className="ts-ai-actions ts-ai-index-actions">
        <button type="button" className="ts-primary" onClick={() => void saveCourseIndex()} disabled={busy || !plan}>Save course index</button>
        <button type="button" className="ts-secondary" onClick={() => void generateChapter(undefined, selectedChapter)} disabled={busy || !model}>Generate selected chapter</button>
        <button type="button" className="ts-secondary" onClick={() => void generateRemainingChapters()} disabled={busy || !model}>Generate remaining chapters</button>
        {planSavedAt && <button type="button" className="ts-secondary" onClick={onOpenDocument}>Open course document ↗</button>}
      </div>
      {!planSavedAt && <p className="ts-ai-mode-note">Save your index before generating lesson content.</p>}
      {planSavedAt && <small className="ts-ai-saved-label">Saved · {new Date(planSavedAt).toLocaleString()}</small>}
      {(stage || batchProgress) && !generated && <div className="ts-ai-progress-panel" role="status" aria-live="polite"><strong>{stage || "Generation progress"}</strong>{batchProgress && <span>{batchProgress.completed} of {batchProgress.total} chapters saved as drafts</span>}{busy && <span className="ts-ai-progress-track"><span /></span>}{busy && <button type="button" className="ts-secondary" onClick={stopInference}>Stop inference</button>}</div>}
      {error && <p className="ts-alert error" role="alert">{error}</p>}{notice && <p className="ts-alert success" role="status">{notice}</p>}
      {savedContentChapters.length > 0 && <><div className="ts-ai-actions ts-ai-book-actions"><button type="button" className="ts-primary" onClick={downloadBookAsPdf}>Download book / Save as PDF</button></div><section className="ts-ai-saved-book"><header className="ts-ai-book-cover ts-ai-book-page"><p className="ts-kicker">SAVED COURSE BOOK</p><h4>{plan.courseTitle}</h4><p>Contents</p><ol>{savedContentChapters.map(chapter => <li key={chapter.id}>Chapter {chapter.sequence}: {chapter.title}{chapter.lessons.length > 0 && <ol>{chapter.lessons.map((lesson, index) => <li key={lesson.id}>{chapter.sequence}.{index + 1} {lesson.title}</li>)}</ol>}</li>)}</ol><small className="ts-ai-page-number">Page 1 of {totalBookPages}</small></header>{savedBookPages.map((page, pageIndex) => <article className="ts-ai-saved-book-chapter ts-ai-book-page" key={page.chapter.id + "-" + page.partIndex} id={page.partIndex === 0 ? "saved-chapter-" + page.chapter.id : undefined}>{page.partIndex === 0 && <><h5>Chapter {page.chapter.sequence}: {page.chapter.title}</h5>{page.chapter.description && <p>{page.chapter.description}</p>}</>}{page.partIndex > 0 && <p className="ts-ai-page-continuation">Chapter {page.chapter.sequence} · continued</p>}<LessonMarkdown content={page.content}/><small className="ts-ai-page-number">Page {pageIndex + 2} of {totalBookPages}</small></article>)}</section><p className="ts-ai-book-page-count" aria-live="polite">A4 book · {totalBookPages} pages</p></>}
    </div>}
    {batchReviewSummaries.length > 0 && <div className="ts-ai-review"><p className="ts-kicker">BATCH QUALITY REVIEW</p><h4>Reviewer Agent summaries</h4><ul>{batchReviewSummaries.map((summary, index) => <li key={index}>{summary}</li>)}</ul></div>}

    {generated && <div className="ts-ai-generated ts-ai-document-workspace">
      <div className="ts-ai-plan-head"><div><p className="ts-kicker">GENERATED LESSON DOCUMENT</p><h4>{generated.title}</h4><p>{generated.lessons.length} lessons · Draft for teacher review</p></div><button type="button" className="ts-secondary" onClick={() => setEditingGenerated(value => !value)}>{editingGenerated ? "View document" : "Edit draft"}</button></div>
      <div className="ts-ai-paper">
        <header><p>VIRTUAL TEACHER · LESSON MATERIAL</p><h2>{generated.title}</h2><p>{generated.description}</p></header>
        {generated.lessons.map((lesson, index) => <article className="ts-a4-lesson" key={index}>
          {editingGenerated ? <>
            <label>Lesson title<input value={lesson.title} onChange={event => updateGeneratedLesson(index, { title: event.target.value })} maxLength={160} disabled={busy}/></label>
            <label>Lesson summary<input value={lesson.description} onChange={event => updateGeneratedLesson(index, { description: event.target.value })} maxLength={1000} disabled={busy}/></label>
            <label>Lesson content<textarea rows={12} value={lesson.content} onChange={event => updateGeneratedLesson(index, { content: event.target.value })} maxLength={12000} disabled={busy}/></label>
            <label>Duration (minutes)<input type="number" min={1} max={180} value={lesson.durationMinutes} onChange={event => updateGeneratedLesson(index, { durationMinutes: Number(event.target.value) })} disabled={busy}/></label>
          </> : <><h3>{index + 1}. {lesson.title}</h3><p>{lesson.description}</p><LessonMarkdown content={lesson.content}/><small>{lesson.durationMinutes} minutes</small></>}
        </article>)}
      </div>
      {stage.startsWith("Quality Reviewer") && <div className="ts-ai-progress-panel ts-ai-review-progress" role="status" aria-live="polite"><strong>{stage}</strong><span className="ts-ai-progress-track"><span /></span></div>}
      <div className="ts-ai-actions">{generated.lessons.some(lesson => /CONTINUATION SUMMARY/i.test(lesson.content)) && <button type="button" className="ts-secondary" onClick={() => void continueGeneratedChapter()} disabled={busy}>Continue from progress summary</button>}<button type="button" className="ts-secondary" onClick={() => void reviewChapter()} disabled={busy}>{busy && stage.startsWith("Quality Reviewer") ? "Reviewing…" : "Run quality review"}</button><button type="button" className="ts-primary" onClick={() => void saveChapter()} disabled={busy}>Save drafts to course</button></div>
    </div>}

    {review && <div className="ts-ai-review"><p className="ts-kicker">4. QUALITY REVIEW</p><h4>Reviewer Agent feedback</h4><p>{review.overallAssessment}</p><span className={review.readyForTeacherApproval ? "ts-ai-review-ready" : "ts-ai-review-check"}>{review.readyForTeacherApproval ? "No blocking issues identified" : "Review the findings before approval"}</span>
      {review.findings.length ? <ul>{review.findings.map((finding, index) => <li key={index}><strong className={`severity-${finding.severity}`}>{finding.severity.toUpperCase()} · {finding.area}</strong><p>{finding.message}</p>{finding.suggestion && <small>Suggestion: {finding.suggestion}</small>}</li>)}</ul> : <p>No findings returned.</p>}
      <small>The reviewer is advisory only. It never publishes content or replaces the teacher&apos;s judgement.</small>
    </div>}
  </section>;
}
