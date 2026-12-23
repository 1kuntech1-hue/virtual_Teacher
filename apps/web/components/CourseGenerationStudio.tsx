"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import type { ChangeEvent, FormEvent } from "react";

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
type ReviewFinding = { severity: "info" | "warning" | "critical"; area: string; message: string; suggestion: string };
type ChapterReview = {
  overallAssessment: string; findings: ReviewFinding[]; readyForTeacherApproval: boolean;
};
type Props = { courseId: string; tenantId: string; courseTitle: string; creationMode: "guided" | "full"; initialSourceMode?: "topic" | "notes" | "hybrid"; onSaved: () => void; onOpenDocument: () => void };

const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
const COURSE_API = "/api/v1/tenant/teacher/courses";

async function csrfToken(): Promise<string> {
  const response = await fetch(API + "/api/v1/auth/csrf", { credentials: "include", cache: "no-store" });
  const data = await response.json().catch(() => null);
  if (!response.ok || !data?.requestToken) throw new Error("Security token unavailable. Refresh and try again.");
  return data.requestToken;
}

async function request<T>(path: string, tenantId: string, method = "GET", body?: unknown): Promise<T> {
  const headers = new Headers({ "X-Tenant-Id": tenantId });
  if (body !== undefined) headers.set("Content-Type", "application/json");
  if (method !== "GET") headers.set("X-CSRF-TOKEN", await csrfToken());
  const response = await fetch(API + path, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
    credentials: "include", cache: "no-store",
  });
  const data = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) throw new Error(data?.detail || data?.error || data?.title || `Request failed (${response.status})`);
  return data as T;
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
  const [indexTitle, setIndexTitle] = useState(`${courseTitle} — Detailed Course Index`);
  const [curriculumDepth, setCurriculumDepth] = useState<"standard" | "comprehensive">("comprehensive");
  const [sourceText, setSourceText] = useState("");
  const [outlineText, setOutlineText] = useState("");
  const [audience, setAudience] = useState("Beginner learners");
  const [language, setLanguage] = useState("English");
  const [plan, setPlan] = useState<CoursePlan | null>(null);
  const [selectedChapter, setSelectedChapter] = useState(0);
  const [generated, setGenerated] = useState<GeneratedChapter | null>(null);
  const [review, setReview] = useState<ChapterReview | null>(null);
  const [batchReviewSummaries, setBatchReviewSummaries] = useState<string[]>([]);
  const [batchProgress, setBatchProgress] = useState<{ completed: number; total: number } | null>(null);
  const [busy, setBusy] = useState(false);
  const [stage, setStage] = useState("");
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [planSavedAt, setPlanSavedAt] = useState("");
  const [restoringPlan, setRestoringPlan] = useState(true);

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
    let active = true;
    setRestoringPlan(true);
    setPlan(null);
    setIndexTitle(`${courseTitle} — Detailed Course Index`);
    setCurriculumDepth("comprehensive");
    setPlanSavedAt("");
    setSubject("");
    setSourceText("");
    setOutlineText("");
    void request<SavedPlanDraft>(`${COURSE_API}/${courseId}/ai/plan-draft`, tenantId).then(saved => {
      if (!active || !saved) return;
      const restored = saved.plan as CoursePlan;
      if (!restored?.chapters?.length) return;
      setPlan(restored);
      setSourceMode(creationMode === "full" ? "topic" : (saved.sourceMode === "notes" || saved.sourceMode === "hybrid" ? saved.sourceMode : "hybrid"));
      setSubject(saved.subject ?? restored.subject ?? "");
      setIndexTitle(restored.indexTitle ?? `${courseTitle} — Detailed Course Index`);
      setCurriculumDepth(saved.curriculumDepth === "standard" ? "standard" : "comprehensive");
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

  async function saveCourseIndex() {
    if (!plan) return;
    setBusy(true); setError(""); setNotice("");
    try {
      const saved = await request<{ updatedAtUtc: string }>(`${COURSE_API}/${courseId}/ai/plan-draft`, tenantId, "PUT", {
        plan, sourceMode, subject, sourceText, outlineText, audience, language, model, curriculumDepth,
      });
      setPlanSavedAt(saved.updatedAtUtc);
      setNotice("Course index and source material saved. You can safely leave this page and continue later.");
      onSaved();
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not save the course index.");
    } finally { setBusy(false); }
  }

  const currentChapter = plan?.chapters[selectedChapter] ?? null;
  const sourceHint = useMemo(() => {
    if (sourceMode === "topic") return "Describe the subject, topic, or skills you want the AI to teach. The model will design the curriculum from its own knowledge.";
    if (sourceMode === "notes") return "Paste your notes, syllabus, or extracted study material. The AI will use this material as its primary source.";
    return "Describe the subject and paste your notes. The AI will use your material first and add relevant supporting topics.";
  }, [sourceMode]);

  async function createPlan(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true); setStage("Course Planner Agent is designing the index…"); setError(""); setNotice("");
    setPlan(null); setGenerated(null); setReview(null); setBatchProgress(null); setBatchReviewSummaries([]);
    const combinedSource = sourceMode === "topic" ? [subject.trim(), sourceText.trim()].filter(Boolean).join("\n\n") : [outlineText.trim(), sourceText.trim()].filter(Boolean).join("\n\n--- Teacher notes ---\n\n") || subject.trim();
    try {
      const result = await request<CoursePlan>(`${COURSE_API}/${courseId}/ai/plan`, tenantId, "POST", {
        subject, indexTitle: indexTitle.trim() || `${courseTitle} — Detailed Course Index`, curriculumDepth, sourceMode, sourceText: combinedSource, targetAudience: audience, teachingLanguage: language, model,
      });
      setPlan(result); setIndexTitle(result.indexTitle || indexTitle); setSelectedChapter(0);
      setPlanSavedAt("");
      setNotice("Course index generated. It is not saved yet; click Save course index when you are ready.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not generate the course index.");
    } finally { setBusy(false); setStage(""); }
  }

  async function generateRemainingChapters() {
    if (!plan) return;
    setBusy(true); setError(""); setNotice("");
    let savedCount = 0;
    setBatchProgress({ completed: 0, total: plan.chapters.length - selectedChapter });
    const summaries: string[] = [];
    try {
      for (let index = selectedChapter; index < plan.chapters.length; index += 1) {
        const planned = plan.chapters[index];
        setStage(`Generating Chapter ${planned.sequence} of ${plan.chapters.length}: ${planned.title}`);
        const result = await request<{ chapter: GeneratedChapter }>(`${COURSE_API}/${courseId}/ai/chapter`, tenantId, "POST", {
          subject: plan.subject, chapterTitle: planned.title, chapterDescription: planned.description,
          chapterSequence: planned.sequence, courseContext: JSON.stringify(plan), sourceMode, sourceText: (sourceMode === "topic" ? [subject.trim(), sourceText.trim()].filter(Boolean).join("\n\n") : [outlineText.trim(), sourceText.trim()].filter(Boolean).join("\n\n--- Teacher notes ---\n\n")) || plan.subject,
          targetAudience: audience, teachingLanguage: language, model,
        });
        setStage(`Quality Reviewer Agent checking Chapter ${planned.sequence}…`);
        const reviewed = await request<ChapterReview>(`${COURSE_API}/${courseId}/ai/chapter/review`, tenantId, "POST", {
          chapter: result.chapter, teachingLanguage: language, model,
        });
        summaries.push(`${planned.title}: ${reviewed.overallAssessment} (${reviewed.findings.length} finding(s))`);
        setBatchReviewSummaries([...summaries]);
        setStage(`Saving Chapter ${planned.sequence} and its lessons as drafts…`);
        const base = `${COURSE_API}/${courseId}/content`;
        const saved = await request<{ id: string }>(base + "/chapters", tenantId, "POST", {
          title: result.chapter.title, description: result.chapter.description, sequence: result.chapter.sequence,
        });
        for (const lesson of result.chapter.lessons) {
          await request(base + `/chapters/${saved.id}/lessons`, tenantId, "POST", lesson);
        }
        savedCount += 1;
        setBatchProgress({ completed: savedCount, total: plan.chapters.length - selectedChapter });
      }
      setBatchReviewSummaries(summaries);
      setNotice(`Generated, quality-checked and saved ${savedCount} chapter(s) as drafts. Review all chapters and lessons in Course structure before publishing.`);
      setGenerated(null); setReview(null); onSaved();
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Generation stopped. Chapters already saved remain available as drafts.");
      if (savedCount > 0) setNotice(`${savedCount} chapter(s) were saved before generation stopped. You can continue from the next chapter.`);
    } finally { setBusy(false); setStage(""); }
  }

  async function generateChapter() {
    if (!plan || !currentChapter) return;
    setBusy(true); setStage(`Lesson Teacher Agent is generating Chapter ${currentChapter.sequence}…`); setError(""); setNotice("");
    setGenerated(null); setReview(null);
    try {
      const result = await request<{ chapter: GeneratedChapter }>(`${COURSE_API}/${courseId}/ai/chapter`, tenantId, "POST", {
        subject: plan.subject,
        chapterTitle: currentChapter.title,
        chapterDescription: currentChapter.description,
        chapterSequence: currentChapter.sequence,
        courseContext: JSON.stringify(plan),
        sourceMode,
        sourceText: [outlineText.trim(), sourceText.trim()].filter(Boolean).join("\n\n--- Teacher notes ---\n\n") || subject.trim() || plan.subject,
        targetAudience: audience,
        teachingLanguage: language,
        model,
      });
      setGenerated(result.chapter);
      setNotice("Chapter draft generated. Run the quality review, then save it to your course.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not generate this chapter.");
    } finally { setBusy(false); setStage(""); }
  }

  async function reviewChapter() {
    if (!generated) return;
    setBusy(true); setStage("Quality Reviewer Agent is checking accuracy, coverage and clarity…"); setError(""); setNotice("");
    try {
      const result = await request<ChapterReview>(`${COURSE_API}/${courseId}/ai/chapter/review`, tenantId, "POST", {
        chapter: generated, teachingLanguage: language, model,
      });
      setReview(result);
      setNotice("Quality review completed. This is advisory; you remain responsible for approval.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not review this chapter.");
    } finally { setBusy(false); setStage(""); }
  }

  async function saveChapter() {
    if (!generated) return;
    setBusy(true); setStage("Saving chapter and lesson drafts…"); setError(""); setNotice("");
    try {
      const base = `${COURSE_API}/${courseId}/content`;
      const chapter = await request<{ id: string }>(base + "/chapters", tenantId, "POST", {
        title: generated.title,
        description: generated.description,
        sequence: generated.sequence,
      });
      for (const lesson of generated.lessons) {
        await request(base + `/chapters/${chapter.id}/lessons`, tenantId, "POST", lesson);
      }
      setNotice(`Saved "${generated.title}" and ${generated.lessons.length} lesson draft(s) to your course. Review them in the course structure before publishing.`);
      setGenerated(null); setReview(null);
      onSaved();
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
    <form className="ts-ai-source" onSubmit={createPlan}>
      <h4>1. {creationMode === "full" ? "Full AI creation · Topic" : "AI + my input · Choose your source"}</h4>
      <label>Course index name<input value={indexTitle} onChange={event => { setPlanSavedAt(""); setIndexTitle(event.target.value); }} maxLength={160} placeholder="e.g. Python Programming — Detailed Curriculum" required disabled={busy}/><small>This is the title printed above the detailed numbered syllabus.</small></label>
      <label>Curriculum detail<select value={curriculumDepth} onChange={event => { setPlanSavedAt(""); setCurriculumDepth(event.target.value as "standard" | "comprehensive"); }} disabled={busy}><option value="standard">Standard · 5–10 chapters</option><option value="comprehensive">Comprehensive · 8–15 chapters with detailed subsections</option></select><small>Comprehensive is recommended for full courses such as Python, data science and AI.</small></label>
      {creationMode === "full" ? <p className="ts-ai-mode-note">The AI will create the curriculum from the topic you provide.</p> : <div className="ts-ai-source-options">
        <button type="button" className={sourceMode === "notes" ? "selected" : ""} onClick={() => { setPlanSavedAt(""); setSourceMode("notes"); }} disabled={busy}><strong>My notes</strong><span>Use your syllabus and notes as the primary source.</span></button>
        <button type="button" className={sourceMode === "hybrid" ? "selected" : ""} onClick={() => { setPlanSavedAt(""); setSourceMode("hybrid"); }} disabled={busy}><strong>Notes + AI</strong><span>Use your material and let AI add supporting topics.</span></button>
      </div>}
      <label>{sourceMode === "topic" ? "Topic name" : "Subject or course topic"}<input value={subject} onChange={event => { setPlanSavedAt(""); setSubject(event.target.value); }} placeholder="e.g. Generative AI, Python Programming, Class 10 Mathematics" maxLength={100} disabled={busy} required={sourceMode === "topic"}/></label>
      {sourceMode !== "topic" && <label>Existing course structure (optional)
        <textarea value={outlineText} onChange={event => { setPlanSavedAt(""); setOutlineText(event.target.value); }} rows={5} maxLength={20000} placeholder={"Paste your existing chapter-wise structure here, for example:\n1. Introduction to Generative AI\n2. Large Language Models\n3. Prompt Engineering\n4. RAG and AI Agents"} disabled={busy}/>
        <small>Use this when you already have chapter names or a syllabus outline. The AI will organise and refine it into an editable course index.</small>
      </label>}
      {sourceMode !== "topic" && <label className="ts-ai-file">Upload text notes (.txt or .md)
        <input type="file" accept=".txt,.md,text/plain,text/markdown" disabled={busy} onChange={async (event: ChangeEvent<HTMLInputElement>) => {
          const file = event.target.files?.[0];
          if (!file) return;
          const text = await file.text();
          setPlanSavedAt(""); setSourceText(text.slice(0, 40000));
          setNotice(text.length > 40000 ? "File text was limited to the 40,000 character input maximum." : `Loaded ${file.name} into the notes field.`);
        }}/>
      </label>}
      <label>{sourceMode === "topic" ? "Additional course brief (optional)" : "Detailed notes / syllabus / source material"}
        <textarea value={sourceText} onChange={event => { setPlanSavedAt(""); setSourceText(event.target.value); }} rows={6} maxLength={40000} placeholder={sourceMode === "topic" ? "Optional: add learning goals, target skills or other course instructions." : "Paste detailed notes, syllabus, textbook extracts or study material here…"} required={sourceMode !== "topic" && !outlineText.trim()} disabled={busy}/>
        <small>{sourceHint} You can provide a chapter outline, detailed notes, or both. Current file upload supports .txt and .md; PDF/DOCX/PPTX ingestion is not implemented yet.</small>
      </label>
      <button className="ts-primary" type="submit" disabled={busy || !model || !subject.trim() || (sourceMode !== "topic" && !sourceText.trim() && !outlineText.trim())}>{busy && stage.startsWith("Course Planner") ? "Planning…" : "Generate course index →"}</button>
    </form>

    {!plan && stage && <p className="ts-ai-progress" role="status">{stage}</p>}
    {!plan && error && <p className="ts-alert error" role="alert">{error}</p>}
    {!plan && notice && <p className="ts-alert success" role="status">{notice}</p>}

    {plan && <div className="ts-ai-plan">
      <div className="ts-ai-plan-head"><div><p className="ts-kicker">2. REVIEW THE COURSE INDEX</p><h4>{plan.courseTitle}</h4><p>{plan.overview}</p><label>Index title<input value={indexTitle} onChange={event => { setPlanSavedAt(""); setIndexTitle(event.target.value); setPlan(current => current ? { ...current, indexTitle: event.target.value } : current); }} maxLength={160}/></label></div><span>{plan.chapters.length} chapters</span></div>
      <aside className="ts-ai-guardrails"><strong>Curriculum guardrails</strong><span>Up to 20 editable chapters in the builder · Up to 15 subsections per chapter · Numbering is maintained automatically · Teacher reviews and saves the index before lesson generation · Nothing is published automatically.</span></aside>
      {plan.learningOutcomes.length > 0 && <div className="ts-ai-outcomes"><strong>Learning outcomes</strong><ul>{plan.learningOutcomes.map((item, i) => <li key={i}>{item}</li>)}</ul></div>}
      <div className="ts-ai-chapter-layout">
        <div className="ts-ai-chapter-nav">{plan.chapters.map((chapter, index) => <button type="button" key={index} className={selectedChapter === index ? "active" : ""} onClick={() => { setSelectedChapter(index); setGenerated(null); setReview(null); }} disabled={busy}><span>{chapter.sequence}</span><strong>{chapter.title}</strong></button>)}</div>
        {currentChapter && <div className="ts-ai-chapter-editor">
          <label>Chapter title<input value={currentChapter.title} onChange={event => updatePlannedChapter(selectedChapter, { title: event.target.value })} maxLength={160} disabled={busy}/></label>
          <label>Chapter description<textarea rows={2} value={currentChapter.description} onChange={event => updatePlannedChapter(selectedChapter, { description: event.target.value })} maxLength={1000} disabled={busy}/></label>
          <label>Learning objectives (one per line)
            <textarea rows={4} value={currentChapter.learningObjectives.join("\n")} onChange={event => updatePlannedChapter(selectedChapter, { learningObjectives: event.target.value.split("\n").map(item => item.trim()).filter(Boolean) })} disabled={busy}/>
          </label>
          <div className="ts-ai-subsections">
            <div className="ts-ai-subsections-head"><strong>Detailed subsections</strong><span>{(currentChapter.sections ?? []).length}/15</span></div>
            {(currentChapter.sections ?? []).map((section, sectionIndex) => <article className="ts-ai-subsection-editor" key={sectionIndex}>
              <label><span>{currentChapter.sequence}.{section.sequence} · Subsection title</span><input value={section.title} maxLength={180} onChange={event => updatePlannedSection(selectedChapter, sectionIndex, { title: event.target.value })} disabled={busy}/></label>
              <label>Description<textarea rows={2} value={section.description} maxLength={1000} onChange={event => updatePlannedSection(selectedChapter, sectionIndex, { description: event.target.value })} disabled={busy}/></label>
              <label>Learning objectives (one per line)<textarea rows={2} value={(section.learningObjectives ?? []).join("\n")} onChange={event => updatePlannedSection(selectedChapter, sectionIndex, { learningObjectives: event.target.value.split("\n").map(item => item.trim()).filter(Boolean) })} disabled={busy}/></label>
              <button type="button" className="ts-text-button" onClick={() => removePlannedSection(selectedChapter, sectionIndex)} disabled={busy}>Remove subsection</button>
            </article>)}
            <button type="button" className="ts-secondary" onClick={() => addPlannedSection(selectedChapter)} disabled={busy || (currentChapter.sections ?? []).length >= 15}>＋ Add subsection</button>
          </div>
          <div className="ts-ai-actions"><button type="button" className="ts-secondary" onClick={addPlannedChapter} disabled={busy || plan.chapters.length >= 20}>＋ Add chapter</button><button type="button" className="ts-secondary" onClick={removePlannedChapter} disabled={busy || plan.chapters.length <= 1}>Remove chapter</button><button type="button" className="ts-secondary" onClick={() => movePlannedChapter(-1)} disabled={busy || selectedChapter === 0}>Move up</button><button type="button" className="ts-secondary" onClick={() => movePlannedChapter(1)} disabled={busy || selectedChapter >= plan.chapters.length - 1}>Move down</button><button type="button" className="ts-primary" onClick={() => void generateChapter()} disabled={busy || !model || !planSavedAt}>{busy && stage.startsWith("Lesson Teacher") ? "Generating…" : `Generate Chapter ${currentChapter.sequence}`}</button><button type="button" className="ts-secondary" onClick={() => setSelectedChapter(index => Math.min(index + 1, plan.chapters.length - 1))} disabled={busy || selectedChapter >= plan.chapters.length - 1}>Next chapter →</button></div>
        </div>}
      </div>
      <div className="ts-ai-actions ts-ai-index-actions">
        <button type="button" className="ts-primary" onClick={() => void saveCourseIndex()} disabled={busy || !plan}>Save course index</button>
        <button type="button" className="ts-secondary" onClick={() => void generateRemainingChapters()} disabled={busy || !model || !planSavedAt}>Generate remaining chapters sequentially as drafts</button>
        {planSavedAt && <button type="button" className="ts-secondary" onClick={onOpenDocument}>Open A4 course document ↗</button>}
      </div>
      {!planSavedAt && <p className="ts-ai-mode-note">Save the course index before generating chapters. If you edit the index or source material, save it again so the A4 document stays in sync.</p>}
      {planSavedAt && <small className="ts-ai-saved-label">Saved to this course · {new Date(planSavedAt).toLocaleString()}</small>}
      {(stage || batchProgress) && <div className="ts-ai-progress-panel" role="status" aria-live="polite"><strong>{stage || "Batch generation progress"}</strong>{batchProgress && <span>{batchProgress.completed} of {batchProgress.total} chapters saved as drafts</span>}{busy && <span className="ts-ai-progress-track"><span /></span>}</div>}
      {error && <p className="ts-alert error" role="alert">{error}</p>}
      {notice && <p className="ts-alert success" role="status">{notice}</p>}
    </div>}

    {batchReviewSummaries.length > 0 && <div className="ts-ai-review"><p className="ts-kicker">BATCH QUALITY REVIEW</p><h4>Reviewer Agent summaries</h4><ul>{batchReviewSummaries.map((summary, index) => <li key={index}>{summary}</li>)}</ul></div>}

    {generated && <div className="ts-ai-generated">
      <div className="ts-ai-plan-head"><div><p className="ts-kicker">3. CHAPTER DRAFT</p><h4>{generated.title}</h4><p>Edit lesson titles and content before saving.</p></div><span>{generated.lessons.length} lessons</span></div>
      {generated.lessons.map((lesson, index) => <article className="ts-ai-generated-lesson" key={index}>
        <label>Lesson title<input value={lesson.title} onChange={event => updateGeneratedLesson(index, { title: event.target.value })} maxLength={160} disabled={busy}/></label>
        <label>Lesson summary<input value={lesson.description} onChange={event => updateGeneratedLesson(index, { description: event.target.value })} maxLength={1000} disabled={busy}/></label>
        <label>Lesson content<textarea rows={10} value={lesson.content} onChange={event => updateGeneratedLesson(index, { content: event.target.value })} maxLength={12000} disabled={busy}/></label>
        <label>Duration (minutes)<input type="number" min={1} max={180} value={lesson.durationMinutes} onChange={event => updateGeneratedLesson(index, { durationMinutes: Number(event.target.value) })} disabled={busy}/></label>
      </article>)}
      <div className="ts-ai-actions"><button type="button" className="ts-secondary" onClick={() => void reviewChapter()} disabled={busy}>{busy && stage.startsWith("Quality Reviewer") ? "Reviewing…" : "Run quality review"}</button><button type="button" className="ts-primary" onClick={() => void saveChapter()} disabled={busy}>Save chapter as drafts</button></div>
    </div>}

    {review && <div className="ts-ai-review"><p className="ts-kicker">4. QUALITY REVIEW</p><h4>Reviewer Agent feedback</h4><p>{review.overallAssessment}</p><span className={review.readyForTeacherApproval ? "ts-ai-review-ready" : "ts-ai-review-check"}>{review.readyForTeacherApproval ? "No blocking issues identified" : "Review the findings before approval"}</span>
      {review.findings.length ? <ul>{review.findings.map((finding, index) => <li key={index}><strong className={`severity-${finding.severity}`}>{finding.severity.toUpperCase()} · {finding.area}</strong><p>{finding.message}</p>{finding.suggestion && <small>Suggestion: {finding.suggestion}</small>}</li>)}</ul> : <p>No findings returned.</p>}
      <small>The reviewer is advisory only. It never publishes content or replaces the teacher&apos;s judgement.</small>
    </div>}
  </section>;
}
