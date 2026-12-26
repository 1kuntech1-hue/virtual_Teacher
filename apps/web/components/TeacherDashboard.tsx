"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import type { FormEvent, ReactNode } from "react";
import TeacherAvatarStudio from "@/components/TeacherAvatarStudio";
import CourseGenerationStudio from "@/components/CourseGenerationStudio";

type Tenant = { id: string; name: string; role: string };
type Course = { id: string; title: string; description: string; status: string; canManage?: boolean };
type Chapter = { id: string; title: string; description: string; sequence: number };
type Lesson = { id: string; title: string; description: string; content: string; contentType: string; sequence: number; durationMinutes: number | null; isPublished: boolean };
type SavedCoursePlan = { sourceMode?: "topic" | "notes" | "hybrid"; subject?: string; sourceText?: string; outlineText?: string; plan?: { courseTitle?: string; indexTitle?: string; overview?: string; learningOutcomes?: string[]; chapters?: { title: string; description: string; learningObjectives: string[]; sections?: { title: string; description: string; learningObjectives: string[]; sequence: number }[]; sequence: number }[] } };
type Me = { email?: string; displayName?: string; role?: string };
type Tab = "overview" | "courses" | "builder" | "virtual-teacher";
type BuilderMode = "choose" | "manual" | "ai-guided" | "ai-full";
type StickyNotePage = { id: string; title: string; content: string };
const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
const COURSES = "/api/v1/tenant/teacher/courses";

async function csrf(): Promise<string> {
  const response = await fetch(API + "/api/v1/auth/csrf", { credentials: "include", cache: "no-store" });
  const data = await response.json().catch(() => null);
  if (!response.ok || !data?.requestToken) throw new Error("Could not obtain the security token. Refresh and try again.");
  return data.requestToken as string;
}

async function api<T>(path: string, tenantId?: string, method = "GET", body?: unknown): Promise<T> {
  const headers = new Headers();
  if (tenantId) headers.set("X-Tenant-Id", tenantId);
  if (body !== undefined) headers.set("Content-Type", "application/json");
  if (method !== "GET" && method !== "HEAD") headers.set("X-CSRF-TOKEN", await csrf());
  const response = await fetch(API + path, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
    credentials: "include", cache: "no-store"
  });
  const data = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) {
    const validation = data?.errors ? Object.values(data.errors).flat().join(" ") : "";
    throw new Error(data?.error || data?.detail || validation || data?.title || `Request failed (${response.status})`);
  }
  return data as T;
}


function splitDocumentContent(content: string, limit = 1800): string[] {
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


export default function TeacherDashboard() {
  const router = useRouter();
  const [me, setMe] = useState<Me | null>(null);
  const [tenant, setTenant] = useState<Tenant | null>(null);
  const [courses, setCourses] = useState<Course[]>([]);
  const [selectedCourseId, setSelectedCourseId] = useState("");
  const [chapters, setChapters] = useState<Chapter[]>([]);
  const [selectedChapterId, setSelectedChapterId] = useState("");
  const [lessons, setLessons] = useState<Lesson[]>([]);
  const [readerLessons, setReaderLessons] = useState<Record<string, Lesson[]>>({});
  const [savedCoursePlan, setSavedCoursePlan] = useState<SavedCoursePlan | null>(null);
  const [tab, setTab] = useState<Tab>("overview");
  const [builderMode, setBuilderMode] = useState<BuilderMode>("choose");
  const [builderSidebarOpen, setBuilderSidebarOpen] = useState(true);
  const [builderPanel, setBuilderPanel] = useState<"details" | "mode" | "index" | "content" | "document" | "notes">("details");
  const [search, setSearch] = useState("");
  const [courseTitle, setCourseTitle] = useState("");
  const [courseDescription, setCourseDescription] = useState("");
  const [chapterTitle, setChapterTitle] = useState("");
  const [chapterDescription, setChapterDescription] = useState("");
  const [lessonTitle, setLessonTitle] = useState("");
  const [lessonDescription, setLessonDescription] = useState("");
  const [lessonContent, setLessonContent] = useState("");
  const [lessonDuration, setLessonDuration] = useState("10");
  const [editingLessonId, setEditingLessonId] = useState("");
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [theme, setTheme] = useState<"light" | "ai" | "dark">("light");
  const [themeReady, setThemeReady] = useState(false);
  const [brightness, setBrightness] = useState(100);
  const [stickyNotePages, setStickyNotePages] = useState<StickyNotePage[]>([{ id: "page-1", title: "Page 1", content: "" }]);
  const [activeStickyNoteId, setActiveStickyNoteId] = useState("page-1");
  const [stickyNotesSaved, setStickyNotesSaved] = useState(false);

  useEffect(() => {
    let cancelled = false;
    void Promise.resolve().then(() => {
      if (cancelled) return;
      let pages: StickyNotePage[] = [{ id: "page-1", title: "Page 1", content: "" }];
      if (selectedCourseId) {
        try {
          const storedPages = window.localStorage.getItem("vt-course-sticky-notes-pages:" + selectedCourseId);
          if (storedPages) {
            const parsed: unknown = JSON.parse(storedPages);
            if (Array.isArray(parsed) && parsed.every(item => item && typeof item.id === "string" && typeof item.title === "string" && typeof item.content === "string")) {
              pages = parsed as StickyNotePage[];
            }
          } else {
            const legacy = window.localStorage.getItem("vt-course-sticky-notes:" + selectedCourseId) ?? "";
            pages = [{ id: "page-1", title: "Page 1", content: legacy }];
          }
        } catch { pages = [{ id: "page-1", title: "Page 1", content: "" }]; }
      }
      if (!pages.length) pages = [{ id: "page-1", title: "Page 1", content: "" }];
      setStickyNotePages(pages);
      setActiveStickyNoteId(pages[0].id);
      setStickyNotesSaved(true);
    });
    return () => { cancelled = true; };
  }, [selectedCourseId]);

  const activeStickyNote = stickyNotePages.find(page => page.id === activeStickyNoteId) ?? stickyNotePages[0];

  function saveStickyNotes() {
    if (!selectedCourseId) return;
    try {
      window.localStorage.setItem("vt-course-sticky-notes-pages:" + selectedCourseId, JSON.stringify(stickyNotePages));
      window.localStorage.setItem("vt-course-sticky-notes:" + selectedCourseId, stickyNotePages[0]?.content ?? "");
      setStickyNotesSaved(true);
      setNotice("Your course notes were saved in this browser.");
    } catch {
      setError("Could not save notes. Check your browser storage settings.");
    }
  }

  function createStickyNotePage() {
    const pageNumber = stickyNotePages.length + 1;
    const page = { id: "page-" + Date.now().toString(36) + "-" + pageNumber, title: "Page " + pageNumber, content: "" };
    setStickyNotePages(pages => [...pages, page]);
    setActiveStickyNoteId(page.id);
    setStickyNotesSaved(false);
  }

  function updateStickyNoteContent(content: string) {
    if (!activeStickyNote) return;
    setStickyNotePages(pages => pages.map(page => page.id === activeStickyNote.id ? { ...page, content } : page));
    setStickyNotesSaved(false);
  }

  useEffect(() => {
    let cancelled = false;
    try {
      const savedTheme = window.localStorage.getItem("vt-global-theme");
      const savedBrightness = Number(window.localStorage.getItem("vt-teacher-brightness"));
      void Promise.resolve().then(() => {
        if (cancelled) return;
        if (savedTheme === "dark" || savedTheme === "ai" || savedTheme === "light") setTheme(savedTheme);
        if (Number.isFinite(savedBrightness) && savedBrightness >= 70 && savedBrightness <= 120) setBrightness(savedBrightness);
        setThemeReady(true);
      });
    } catch { void Promise.resolve().then(() => { if (!cancelled) setThemeReady(true); }); /* Settings remain usable for this session if storage is unavailable. */ }
    return () => { cancelled = true; };
  }, []);

  useEffect(() => {
    if (!themeReady) return;
    try {
      window.localStorage.setItem("vt-global-theme", theme);
      window.dispatchEvent(new CustomEvent("vt-theme-change", { detail: theme }));
      window.localStorage.setItem("vt-teacher-brightness", String(brightness));
    } catch { /* Ignore unavailable browser storage. */ }
  }, [theme, brightness, themeReady]);

  useEffect(() => {
    const syncTheme = (event: Event) => {
      const next = (event as CustomEvent<"light" | "ai" | "dark">).detail;
      if (next === "light" || next === "ai" || next === "dark") setTheme(next);
    };
    window.addEventListener("vt-theme-change", syncTheme);
    return () => window.removeEventListener("vt-theme-change", syncTheme);
  }, []);

  const selectedCourse = useMemo(() => courses.find(x => x.id === selectedCourseId) ?? null, [courses, selectedCourseId]);
  const selectedChapter = useMemo(() => chapters.find(x => x.id === selectedChapterId) ?? null, [chapters, selectedChapterId]);
  const filteredCourses = useMemo(() => courses.filter(x => (x.title + " " + x.description).toLowerCase().includes(search.toLowerCase())), [courses, search]);
  const unpublishedCourseCount = useMemo(() => courses.filter(x => x.status === "Draft").length, [courses]);
  const contentBase = selectedCourseId ? `${COURSES}/${selectedCourseId}/content` : "";

  const loadContent = useCallback(async (courseId: string, tenantId: string) => {
    const base = `${COURSES}/${courseId}/content`;
    const rows = (await api<Chapter[]>(base + "/chapters", tenantId)).sort((a, b) => a.sequence - b.sequence);
    setChapters(rows);
    // Do not silently hide a failed document read: the A4 reader depends on this record.
    const savedPlan = await api<SavedCoursePlan>(`${COURSES}/${courseId}/ai/plan-draft`, tenantId).catch(cause => {
      throw new Error(cause instanceof Error ? `Could not load the saved AI course document: ${cause.message}` : "Could not load the saved AI course document.");
    });
    setSavedCoursePlan(savedPlan);
    const first = rows[0]?.id ?? "";
    setSelectedChapterId(first);
    const lessonEntries = await Promise.all(rows.map(async chapter => [chapter.id, await api<Lesson[]>(base + `/chapters/${chapter.id}/lessons`, tenantId)] as const));
    const byChapter = Object.fromEntries(lessonEntries);
    setReaderLessons(byChapter);
    setLessons(first ? byChapter[first] ?? [] : []);
  }, []);

  const loadWorkspace = useCallback(async () => {
    setLoading(true); setError("");
    try {
      const current = await api<Me>("/api/v1/me");
      setMe(current);
      if (current.role !== "Teacher") throw new Error(`This account has the ${current.role || "unknown"} role. Sign in with a Teacher account.`);
      const memberships = await api<Tenant[]>("/api/v1/tenants");
      const teacherTenant = memberships.find(x => x.role === "Teacher");
      if (!teacherTenant) throw new Error("Your account is not linked to an institution as a Teacher. Ask Super Admin to add you.");
      const context = await api<{ role: string }>("/api/v1/tenant/context", teacherTenant.id);
      if (context.role !== "Teacher") throw new Error("Teacher access is not available in the selected institution.");
      setTenant(teacherTenant);
      const rows = await api<Course[]>(COURSES, teacherTenant.id);
      setCourses(rows);
      const first = rows[0]?.id ?? "";
      setSelectedCourseId(first);
      if (first) await loadContent(first, teacherTenant.id);
      else { setChapters([]); setLessons([]); setSelectedChapterId(""); }
    } catch (cause) {
      setTenant(null);
      setError(cause instanceof Error ? cause.message : "Could not load your Teacher Studio.");
    } finally { setLoading(false); }
  }, [loadContent]);

  useEffect(() => { void Promise.resolve().then(() => loadWorkspace()); }, [loadWorkspace]);

  async function chooseCourse(id: string) {
    if (!tenant) return;
    setBuilderMode("choose");
    setSelectedCourseId(id); setSelectedChapterId(""); setChapters([]); setLessons([]); setReaderLessons({}); setSavedCoursePlan(null); setError("");
    if (id) {
      try { await loadContent(id, tenant.id); }
      catch (e) { setError(e instanceof Error ? e.message : "Could not load course content."); }
    }
  }

  async function createCourse(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!tenant) return;
    setBusy(true); setError(""); setNotice("");
    try {
      const created = await api<Course>(COURSES, tenant.id, "POST", { title: courseTitle, description: courseDescription });
      const rows = await api<Course[]>(COURSES, tenant.id);
      setCourses(rows); setCourseTitle(""); setCourseDescription("");
      await chooseCourse(created.id); setBuilderMode("choose"); setBuilderPanel("mode"); setTab("builder");
      setNotice("Your course has been created. You own its structure, lessons and publishing decisions.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not create course."); }
    finally { setBusy(false); }
  }

  async function saveCourseDetails(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!tenant || !selectedCourse) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(contentBase, tenant.id, "PUT", { title: selectedCourse.title, description: selectedCourse.description });
      setNotice("Course details saved.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not save course."); }
    finally { setBusy(false); }
  }

  async function createChapter(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!tenant || !selectedCourseId || !chapterTitle.trim()) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(contentBase + "/chapters", tenant.id, "POST", { title: chapterTitle, description: chapterDescription, sequence: chapters.reduce((m, x) => Math.max(m, x.sequence), 0) + 1 });
      setChapterTitle(""); setChapterDescription(""); await loadContent(selectedCourseId, tenant.id);
      setNotice("Chapter added to your course.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not add chapter."); }
    finally { setBusy(false); }
  }

  function startEditLesson(lesson: Lesson) {
    setEditingLessonId(lesson.id); setLessonTitle(lesson.title); setLessonDescription(lesson.description || "");
    setLessonContent(lesson.content || ""); setLessonDuration(String(lesson.durationMinutes ?? 10));
  }

  async function saveLesson(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!tenant || !selectedCourseId || !selectedChapterId) return;
    setBusy(true); setError(""); setNotice("");
    try {
      const sequence = editingLessonId ? (lessons.find(x => x.id === editingLessonId)?.sequence ?? lessons.length + 1) : lessons.reduce((m, x) => Math.max(m, x.sequence), 0) + 1;
      const payload = { title: lessonTitle, description: lessonDescription, content: lessonContent, contentType: "Text", sequence, durationMinutes: Number(lessonDuration) || 0 };
      const path = contentBase + `/chapters/${selectedChapterId}/lessons`;
      if (editingLessonId) await api(path + "/" + editingLessonId, tenant.id, "PUT", payload);
      else await api(path, tenant.id, "POST", payload);
      setEditingLessonId(""); setLessonTitle(""); setLessonDescription(""); setLessonContent(""); setLessonDuration("10");
      setLessons(await api<Lesson[]>(path, tenant.id));
      setNotice(editingLessonId ? "Lesson changes saved." : "Lesson draft created.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not save lesson."); }
    finally { setBusy(false); }
  }

  async function publishCourse() {
    if (!tenant || !selectedCourse) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(`${COURSES}/${selectedCourse.id}/publish`, tenant.id, "POST", {});
      setCourses(rows => rows.map(x => x.id === selectedCourse.id ? { ...x, status: "Published" } : x));
      setNotice("Course published. It can now appear in the student catalogue.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not publish course."); }
    finally { setBusy(false); }
  }

  async function changeCourseStatus(course: Course, action: "publish" | "unpublish" | "archive") {
    if (!tenant) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(`${COURSES}/${course.id}/${action}`, tenant.id, "POST", {});
      const status = action === "publish" ? "Published" : action === "archive" ? "Archived" : "Draft";
      setCourses(rows => rows.map(item => item.id === course.id ? { ...item, status } : item));
      setNotice(action === "publish" ? "Course published." : action === "archive" ? "Course archived." : "Course unpublished and returned to drafts.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not update course status."); }
    finally { setBusy(false); }
  }

  async function removeSavedSourceMaterial() {
    if (!tenant || !selectedCourse || !savedCoursePlan?.plan) return;
    if (!window.confirm("Remove the saved notes and syllabus from this course document? The saved course index and lessons will remain.")) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(`${COURSES}/${selectedCourse.id}/ai/plan-draft`, tenant.id, "PUT", {
        plan: savedCoursePlan.plan,
        sourceMode: savedCoursePlan.sourceMode ?? "notes",
        subject: savedCoursePlan.subject ?? "",
        sourceText: "",
        outlineText: "",
        audience: "Beginner learners",
        language: "English",
        model: ""
      });
      setSavedCoursePlan(current => current ? { ...current, sourceText: "", outlineText: "" } : current);
      setNotice("Saved notes and syllabus removed. Your course index and lessons are unchanged.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not remove saved notes.");
    } finally { setBusy(false); }
  }

  async function deleteCourse(course: Course) {
    if (course.status !== "Draft") {
      setError("Unpublish this course before deleting it.");
      return;
    }
    if (!tenant || !window.confirm(`Delete "${course.title}"? This cannot be undone.`)) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(`${COURSES}/${course.id}`, tenant.id, "DELETE");
      setCourses(rows => rows.filter(item => item.id !== course.id));
      if (selectedCourseId === course.id) {
        setSelectedCourseId(""); setChapters([]); setLessons([]); setSelectedChapterId(""); setBuilderMode("choose");
      }
      setNotice(`"${course.title}" was deleted.`);
    } catch (e) { setError(e instanceof Error ? e.message : "Could not delete course."); }
    finally { setBusy(false); }
  }

  async function toggleLesson(lesson: Lesson) {
    if (!tenant || !selectedChapterId || !selectedCourse) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(contentBase + `/chapters/${selectedChapterId}/lessons/${lesson.id}/publication`, tenant.id, "PUT", { isPublished: !lesson.isPublished });
      setLessons(rows => rows.map(x => x.id === lesson.id ? { ...x, isPublished: !x.isPublished } : x));
      setNotice(lesson.isPublished ? "Lesson hidden from students." : "Lesson published.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not update lesson."); }
    finally { setBusy(false); }
  }

  async function signOut() {
    try { await api("/api/v1/auth/logout", undefined, "POST", {}); }
    finally { router.push("/teacher/login"); }
  }

  const courseIndexContent = (savedCoursePlan?.plan?.chapters ?? []).map(chapter => [
    "## Chapter " + chapter.sequence + ": " + chapter.title,
    chapter.description ?? "",
    ...(chapter.learningObjectives?.length ? ["**Learning objectives**", ...chapter.learningObjectives.map(item => "- " + item)] : []),
    ...(chapter.sections?.length ? ["**Sub-topics**", ...chapter.sections.flatMap(section => [
      "- " + chapter.sequence + "." + section.sequence + " " + section.title + (section.description ? " — " + section.description : ""),
      ...(section.learningObjectives?.map(objective => "  - " + objective) ?? []),
    ])] : []),
  ].filter(Boolean).join("\n\n")).join("\n\n");

  const courseBookPages = selectedCourse ? [
    { kind: "cover" as const },
    ...(courseIndexContent.trim() ? splitDocumentContent(courseIndexContent).map((content, partIndex, parts) => ({
      kind: "index" as const, content, partIndex, partCount: parts.length,
    })) : []),
    ...[
      ...(savedCoursePlan?.outlineText?.trim() ? [{ title: "Course outline / syllabus", content: savedCoursePlan.outlineText }] : []),
      ...(savedCoursePlan?.sourceText?.trim() ? [{ title: "Teacher notes / brief", content: savedCoursePlan.sourceText }] : []),
    ].flatMap(source => splitDocumentContent(source.content).map((content, partIndex, parts) => ({ kind: "source" as const, title: source.title, content, partIndex, partCount: parts.length }))),
    ...chapters.flatMap(chapter => {
      const chapterLessons = readerLessons[chapter.id] ?? [];
      const chapterContent = chapterLessons.map((lesson, lessonIndex) =>
        "### " + (lessonIndex + 1) + ". " + lesson.title + "\n\n" +
        (lesson.description ? lesson.description + "\n\n" : "") +
        (lesson.content || "Lesson content has not been added yet.")
      ).join("\n\n");
      return splitDocumentContent(chapterContent).map((content, partIndex, parts) => ({
        kind: "lesson" as const, chapter, content, partIndex, partCount: parts.length,
      }));
    }),
  ] : [];
  const courseBookPageCount = courseBookPages.length;

  const courseDocument = selectedCourse ? (
    <section className="ts-course-reader ts-course-document">
      <div className="ts-course-reader-toolbar">
        <div><p className="ts-kicker">MY COURSE · DOCUMENT VIEW</p><h3>{selectedCourse.title}</h3><p>{selectedCourse.description || "Course overview and learning material."}</p></div>
        <div className="ts-document-actions">
          {selectedCourse.canManage && selectedCourse.status === "Draft" && <button type="button" className="ts-secondary" onClick={() => { setBuilderMode("manual"); setBuilderPanel("content"); setTab("builder"); }}>Edit course & lessons</button>}
          {selectedCourse.canManage && selectedCourse.status === "Draft" && savedCoursePlan?.plan && <button type="button" className="ts-primary" onClick={() => { setBuilderMode(savedCoursePlan.sourceMode === "notes" || savedCoursePlan.sourceMode === "hybrid" ? "ai-guided" : "ai-full"); setBuilderPanel("index"); setTab("builder"); }}>Edit saved index & notes</button>}
          {selectedCourse.canManage && selectedCourse.status === "Draft" && (savedCoursePlan?.sourceText?.trim() || savedCoursePlan?.outlineText?.trim()) && <button type="button" className="ts-secondary" disabled={busy} onClick={() => void removeSavedSourceMaterial()}>Remove notes</button>}
          {selectedCourse.canManage && selectedCourse.status === "Draft" && <button type="button" className="ts-danger-button" disabled={busy} onClick={() => void deleteCourse(selectedCourse)}>Delete course</button>}
        </div>
      </div>
      <div className="ts-a4-book">
        {courseBookPages.map((page, pageIndex) => <article className="ts-a4-page ts-a4-book-sheet" key={page.kind + "-" + pageIndex}>
          {page.kind === "cover" && <>
            <header className="ts-a4-title"><p>VIRTUAL TEACHER · COURSE MATERIAL</p><h1>{savedCoursePlan?.plan?.courseTitle || selectedCourse.title}</h1><p>{selectedCourse.description || savedCoursePlan?.plan?.overview || "Course study material"}</p></header>
            {savedCoursePlan?.plan?.overview && <section className="ts-a4-section"><h2>Course overview</h2><p>{savedCoursePlan.plan.overview}</p></section>}
            {savedCoursePlan?.plan?.learningOutcomes?.length ? <section className="ts-a4-section"><h2>Learning outcomes</h2><ul>{savedCoursePlan.plan.learningOutcomes.map((item, i) => <li key={i}>{item}</li>)}</ul></section> : null}
            {!savedCoursePlan?.plan && !chapters.length && <p className="ts-reader-empty">This course does not have a saved AI index or lesson content yet. Use Course builder to add material.</p>}
          </>}
          {page.kind === "index" && <section className="ts-a4-section"><p className="ts-kicker">COURSE INDEX{page.partCount > 1 ? " · CONTINUED" : ""}</p><LessonMarkdown content={page.content}/></section>}
          {page.kind === "source" && <section className="ts-a4-section"><p className="ts-kicker">TEACHER MATERIAL</p><h2>{page.title}{page.partCount > 1 ? " · continued" : ""}</h2><pre>{page.content}</pre></section>}
          {page.kind === "lesson" && <section className="ts-a4-section"><p className="ts-kicker">CHAPTER {page.chapter.sequence} · LESSON MATERIAL{page.partIndex > 0 ? " · CONTINUED" : ""}</p>{page.partIndex === 0 && <h2>{page.chapter.title}</h2>}<LessonMarkdown content={page.content}/></section>}
          <small className="ts-a4-page-number">Page {pageIndex + 1} of {courseBookPageCount}</small>
        </article>)}
      </div>
      <div className="ts-a4-page-count" aria-live="polite">A4 course document · {courseBookPageCount} pages</div>
      <div className="ts-document-footer"><button type="button" className="ts-secondary" onClick={() => window.print()}>Print / Save as PDF</button><small>Document preview · A4 page layout</small></div>
    </section>
  ) : null;

  if (loading) return <main className="teacher-studio"><div className="ts-loading">Opening your teaching studio…</div></main>;
  if (!tenant) return <main className="teacher-studio"><header className="ts-header"><Link href="/" className="ts-brand">VT</Link><strong>Teacher Studio</strong></header><section className="ts-access"><p className="ts-kicker">ACCOUNT ACCESS</p><h1>Teacher workspace unavailable</h1><p>{error || "Sign in with your Teacher account."}</p><Link href="/teacher/login" className="ts-primary">Teacher sign in / register</Link><button className="ts-secondary" onClick={() => void loadWorkspace()}>Try again</button></section></main>;

  return <main className="teacher-studio" data-theme={theme} style={{ filter: `brightness(${brightness / 100})` }}>
    <header className="ts-header"><Link href="/" className="ts-brand">VT</Link><div className="ts-brand-copy"><span>VIRTUAL TEACHER</span><strong>Teacher Studio</strong></div><div className="ts-header-right"><span>{me?.displayName || me?.email} · {tenant.name}</span><Link href="/courses">Student catalogue</Link><button type="button" className="ts-settings-trigger" aria-expanded={settingsOpen} onClick={() => setSettingsOpen(open => !open)}>⚙ Settings</button><button onClick={() => void signOut()}>Sign out</button></div></header>
    {settingsOpen && <section className="ts-settings-panel" aria-label="Display settings"><div><strong>Display settings</strong><button type="button" className="ts-settings-close" onClick={() => setSettingsOpen(false)} aria-label="Close settings">×</button></div><label>Appearance<select value={theme} onChange={e => setTheme(e.target.value as "light" | "ai" | "dark")}><option value="light">Light</option><option value="ai">AI theme</option><option value="dark">Dark</option></select></label><label>Brightness <span>{brightness}%</span><input type="range" min="70" max="120" step="5" value={brightness} onChange={e => setBrightness(Number(e.target.value))}/></label><button type="button" className="ts-settings-reset" onClick={() => { setTheme("light"); setBrightness(100); }}>Reset display settings</button><small>Settings are saved in this browser.</small></section> }
    <nav className="ts-nav" aria-label="Teacher workspace">
      {([["overview","Overview"],["courses","My courses"],["builder","Course builder"],["virtual-teacher","Virtual teacher"]] as [Tab,string][]).map(([id,label]) => <button key={id} className={tab === id ? "active" : ""} aria-current={tab === id ? "page" : undefined} onClick={() => setTab(id)}>{label}{id === "courses" && <small className="ts-nav-count">{unpublishedCourseCount}</small>}</button>)}
    </nav>
    <section className="ts-welcome"><div><p className="ts-kicker">YOUR TEACHING STUDIO</p><h1>Your classroom.<br/><span>Your way of teaching.</span></h1><p>Create courses from scratch, organise lessons your way, and decide when students can see your work.</p></div><div className="ts-welcome-mark"><span>VT</span><small>CREATE · TEACH · INSPIRE</small></div></section>
    {error && <p className="ts-alert error" role="alert">{error}</p>}{notice && <p className="ts-alert success" role="status">{notice}</p>}

    {tab === "overview" && <section className="ts-page">
      <div className="ts-metrics"><article><span>MY COURSES</span><strong>{courses.length}</strong></article><article><span>CHAPTERS</span><strong>{chapters.length}</strong></article><article><span>LESSONS IN SELECTED CHAPTER</span><strong>{lessons.length}</strong></article><article><span>UNPUBLISHED COURSES</span><strong>{unpublishedCourseCount}</strong></article></div>
      <div className="ts-section-heading"><div><p className="ts-kicker">GET STARTED</p><h2>What would you like to do?</h2></div></div>
      <div className="ts-action-grid"><button onClick={() => setTab("builder")}><b>＋</b><strong>Create a course</strong><span>Start with your own subject, title and description.</span></button><button onClick={() => setTab("builder")}><b>▤</b><strong>Design lessons</strong><span>Build chapters, write lesson content and publish.</span></button><button onClick={() => setTab("virtual-teacher")}><b>◉</b><strong>Virtual teacher setup</strong><span>Explore the avatar setup stage and what is available.</span></button></div>
      <div className="ts-section-heading"><div><p className="ts-kicker">YOUR WORK</p><h2>Recently created courses</h2></div><button className="ts-text-button" onClick={() => setTab("courses")}>View all courses →</button></div>
      {courses.length ? <div className="ts-course-grid">{courses.slice(0,3).map(course => <button className="ts-course-card" key={course.id} onClick={() => { void chooseCourse(course.id); setTab("courses"); }}><span className={course.status === "Published" ? "ts-status published" : "ts-status"}>{course.status}</span><strong>{course.title}</strong><small>{course.description || "Add a course description"}</small><em>Open course →</em></button>)}</div> : <div className="ts-empty"><h3>Your first course starts here</h3><p>You are free to create your own course. It does not need to be assigned by an Owner.</p><button className="ts-primary" onClick={() => setTab("builder")}>Create my first course</button></div>}
    </section>}

    {tab === "courses" && <section className="ts-page">
      <div className="ts-section-heading"><div><p className="ts-kicker">INDEPENDENT COURSE CREATION</p><h2>My courses</h2><p>Create and manage courses that you own. Institution assignments are optional and do not limit your own work.</p></div></div>
      <div className="ts-section-heading"><div><p className="ts-kicker">COURSE LIBRARY</p><h2>All my courses ({courses.length})</h2></div><input className="ts-search" value={search} onChange={e => setSearch(e.target.value)} placeholder="Search courses…"/></div>
      {filteredCourses.length ? <div className="ts-course-grid">{filteredCourses.map(course => <article className="ts-course-card-wrap" key={course.id}><button className="ts-course-card" onClick={() => { void chooseCourse(course.id); setTab("courses"); }}><span className={course.status === "Published" ? "ts-status published" : "ts-status"}>{course.status}</span><strong>{course.title}</strong><small>{course.description || "No description yet"}</small><em>Open course →</em></button><div className="ts-course-management" aria-label={`Manage ${course.title}`}>{course.canManage && <>{course.status === "Draft" && <><button type="button" disabled={busy} onClick={() => void changeCourseStatus(course, "publish")}>Publish</button><button type="button" className="ts-danger-button" disabled={busy} onClick={() => void deleteCourse(course)}>Delete</button></>}{course.status === "Published" && <button type="button" disabled={busy} onClick={() => void changeCourseStatus(course, "unpublish")}>Unpublish</button>}</>}</div></article>)}</div> : <div className="ts-empty"><p>No courses found. Create your first course in Course builder.</p><button className="ts-primary" onClick={() => setTab("builder")}>Go to Course builder</button></div>}
      {selectedCourse && courseDocument}
    </section>}

    {(tab === "builder" || (selectedCourse && (builderMode === "ai-guided" || builderMode === "ai-full"))) && <section className="ts-page ts-builder-page" style={{ display: tab === "builder" ? "block" : "none" }}>
      <div className={builderSidebarOpen ? "ts-builder-shell" : "ts-builder-shell sidebar-collapsed"}>
        <aside className="ts-builder-sidebar" aria-label="Course builder navigation">
          <div className="ts-builder-sidebar-head"><strong>COURSE BUILDER</strong><button type="button" onClick={() => setBuilderSidebarOpen(open => !open)} aria-label={builderSidebarOpen ? "Hide course builder sidebar" : "Show course builder sidebar"} title={builderSidebarOpen ? "Hide sidebar" : "Show sidebar"}>{builderSidebarOpen ? "◧" : "☰"}</button></div>
          <button type="button" className={builderPanel === "details" ? "active" : ""} onClick={() => setBuilderPanel("details")}><span>▣</span> Course details</button>
          <button type="button" className={builderPanel === "mode" || builderPanel === "index" || builderPanel === "content" ? "active" : ""} onClick={() => { setBuilderPanel("mode"); setBuilderMode("choose"); }}><span>◇</span> Build course</button>
          <button type="button" className={builderPanel === "document" ? "active" : ""} onClick={() => setBuilderPanel("document")} disabled={!selectedCourse}><span>▤</span> Course document</button>
          <button type="button" className={builderPanel === "notes" ? "active" : ""} onClick={() => setBuilderPanel("notes")} disabled={!selectedCourse}><span>▧</span> Sticky notes</button>
        </aside>
        <div className="ts-builder-main">
      <div className="ts-section-heading"><div><p className="ts-kicker">DESIGN YOUR LEARNING EXPERIENCE</p><h2>Course builder</h2><p>You control the title, structure, lesson content and publishing decisions.</p></div><select className="ts-course-select" value={selectedCourseId} onChange={e => void chooseCourse(e.target.value)}><option value="">Choose one of my courses</option>{courses.map(x => <option key={x.id} value={x.id}>{x.title}</option>)}</select></div>
      {builderPanel === "details" &&       <form className="ts-create-course" onSubmit={createCourse}><h3>Create a new course</h3><label>Course title<input value={courseTitle} onChange={e => setCourseTitle(e.target.value)} placeholder="e.g. Python Programming for Beginners" required maxLength={160}/></label><label>What will students learn?<textarea value={courseDescription} onChange={e => setCourseDescription(e.target.value)} placeholder="Write a short course description…" rows={3} maxLength={4000}/></label><button className="ts-primary" disabled={busy || !courseTitle.trim()}>{busy ? "Creating…" : "Create course →"}</button></form>}
      {!selectedCourse ? <div className="ts-empty"><h3>Choose a course to continue</h3><p>Select one of your existing courses above, or create a new course using the form in Course builder.</p><button className="ts-secondary" onClick={() => setTab("courses")}>View My courses</button></div> : <>
        {builderPanel === "details" && <div className="ts-builder-head"><div><span className={selectedCourse.status === "Published" ? "ts-status published" : "ts-status"}>{selectedCourse.status}</span><h3>Course details</h3><form className="ts-course-settings" onSubmit={saveCourseDetails}><label>Course title<input value={selectedCourse.title} onChange={e => setCourses(rows => rows.map(x => x.id === selectedCourse.id ? { ...x, title: e.target.value } : x))} required maxLength={160} disabled={selectedCourse.status !== "Draft"}/></label><label>Course description<textarea value={selectedCourse.description} onChange={e => setCourses(rows => rows.map(x => x.id === selectedCourse.id ? { ...x, description: e.target.value } : x))} rows={2} maxLength={4000} disabled={selectedCourse.status !== "Draft"}/></label>{selectedCourse.status === "Draft" && <button disabled={busy}>Save course details</button>}</form></div><div className="ts-course-lifecycle-actions">{selectedCourse.canManage && selectedCourse.status === "Draft" && <button className="ts-primary" disabled={busy} onClick={() => void publishCourse()}>Publish course</button>}{selectedCourse.canManage && selectedCourse.status === "Published" && <button className="ts-secondary" disabled={busy} onClick={() => void changeCourseStatus(selectedCourse, "unpublish")}>Unpublish course</button>}{selectedCourse.status === "Published" && <p className="ts-published-lock">This course is published and read-only. Unpublish it to edit or delete it.</p>}</div></div>}
        {builderPanel === "document" && courseDocument}
        {builderPanel === "mode" && <div className="ts-build-mode">
          <div className="ts-build-mode-head"><span className={selectedCourse.status === "Published" ? "ts-status published" : "ts-status"}>{selectedCourse.status}</span><h3>{selectedCourse.title}</h3><p>How would you like to build this course?</p></div>
          <div className="ts-build-mode-grid">
            <button type="button" disabled={selectedCourse.status !== "Draft"} onClick={() => { setBuilderMode("manual"); setBuilderPanel("content"); }}><span>01</span><strong>Build manually</strong><small>You create the chapters, lessons and learning material yourself.</small><em>Open manual builder →</em></button>
            <button type="button" disabled={selectedCourse.status !== "Draft"} onClick={() => { setBuilderMode("ai-guided"); setBuilderPanel("index"); }}><span>02</span><strong>AI + my input</strong><small>Provide your syllabus, chapter structure or notes. AI helps organise and write the course.</small><em>Build with my material →</em></button>
            <button type="button" disabled={selectedCourse.status !== "Draft"} onClick={() => { setBuilderMode("ai-full"); setBuilderPanel("index"); }}><span>03</span><strong>Full AI creation</strong><small>Give AI a topic and let it propose the course index and lesson drafts for your review.</small><em>Generate with AI →</em></button>
          </div>
        </div>}
        {builderPanel === "content" && builderMode === "manual" && <>
        <button type="button" className="ts-text-button" onClick={() => { setBuilderMode("choose"); setBuilderPanel("mode"); }}>← Change course-building mode</button>

        <div className="ts-builder-grid">
          <div className="ts-builder-panel"><div className="ts-section-heading"><h3>Course structure</h3><span>{chapters.length} chapters</span></div>{chapters.map(chapter => <button key={chapter.id} className={selectedChapterId === chapter.id ? "ts-chapter active" : "ts-chapter"} onClick={() => { setSelectedChapterId(chapter.id); if (tenant) void api<Lesson[]>(`${contentBase}/chapters/${chapter.id}/lessons`, tenant.id).then(setLessons).catch(e => setError(e.message)); }}><span>{chapter.sequence}</span><strong>{chapter.title}</strong></button>)}{selectedCourse.status === "Draft" ? <form className="ts-inline-form" onSubmit={createChapter}><h4>Add a chapter</h4><input value={chapterTitle} onChange={e => setChapterTitle(e.target.value)} placeholder="Chapter name" required/><input value={chapterDescription} onChange={e => setChapterDescription(e.target.value)} placeholder="Short description (optional)"/><button disabled={busy}>＋ Add chapter</button></form> : <p className="ts-published-lock">Published course structure is read-only. Unpublish the course to add or change chapters.</p>}</div>
          <div className="ts-builder-panel"><div className="ts-section-heading"><div><h3>{selectedChapter?.title || "Choose a chapter"}</h3><span>{lessons.length} lessons</span></div></div>{selectedChapter && <><div className="ts-lesson-list">{lessons.map(lesson => <article className="ts-lesson" key={lesson.id}><div><strong>{lesson.title}</strong><p>{lesson.description || "No description"} · {lesson.durationMinutes ?? 10} min</p><span>{lesson.isPublished ? "Visible to students" : "Draft"}</span></div><button disabled={selectedCourse.status !== "Draft"} onClick={() => startEditLesson(lesson)}>Edit</button><button disabled={busy || selectedCourse.status !== "Draft"} onClick={() => void toggleLesson(lesson)}>{lesson.isPublished ? "Hide" : "Publish"}</button></article>)}</div>{selectedCourse.status === "Draft" ? <form className="ts-inline-form ts-lesson-form" onSubmit={saveLesson}><h4>{editingLessonId ? "Edit lesson" : "Create a lesson"}</h4><input value={lessonTitle} onChange={e => setLessonTitle(e.target.value)} placeholder="Lesson title" required/><input value={lessonDescription} onChange={e => setLessonDescription(e.target.value)} placeholder="Short lesson summary"/><textarea value={lessonContent} onChange={e => setLessonContent(e.target.value)} rows={8} placeholder="Write the lesson explanation, examples, activities and recap…"/><label>Duration in minutes<input type="number" min="0" max="600" value={lessonDuration} onChange={e => setLessonDuration(e.target.value)}/></label><div><button disabled={busy}>{editingLessonId ? "Save lesson" : "Add lesson"}</button>{editingLessonId && <button type="button" className="ts-secondary" onClick={() => { setEditingLessonId(""); setLessonTitle(""); setLessonDescription(""); setLessonContent(""); }}>Cancel</button>}</div></form> : <p className="ts-published-lock">Published lesson content is read-only. Unpublish the course to edit lessons.</p>}</>}</div>
        </div>
        </>}
        {builderPanel === "notes" && <section className="ts-course-sticky-notes">
          <div className="ts-section-heading"><div><p className="ts-kicker">PERSONAL COURSE NOTES</p><h3>Sticky notes</h3><p>Keep reminders, ideas, examples and teaching points for this course. These notes are private to this browser.</p></div><div className="ts-sticky-note-actions"><button type="button" className="ts-secondary" onClick={createStickyNotePage}>＋ Create new note</button><button type="button" className="ts-primary" onClick={saveStickyNotes}>Save notes</button></div></div>
          <nav className="ts-sticky-note-tabs" aria-label="Sticky note pages">
            {stickyNotePages.map((page, index) => <button type="button" key={page.id} className={page.id === activeStickyNote?.id ? "active" : ""} onClick={() => setActiveStickyNoteId(page.id)}>Page {index + 1}</button>)}
          </nav>
          <article className="ts-sticky-note-paper">
            <div className="ts-sticky-note-pin" aria-hidden="true">●</div>
            <label htmlFor="vt-course-sticky-notes">{activeStickyNote?.title ?? "Your notes"}</label>
            <textarea id="vt-course-sticky-notes" value={activeStickyNote?.content ?? ""} onChange={event => updateStickyNoteContent(event.target.value)} placeholder="Write anything you want to remember for this course…" rows={22}/>
            <small>{stickyNotesSaved ? "Saved in this browser" : "Unsaved changes"} · Page {Math.max(1, stickyNotePages.findIndex(page => page.id === activeStickyNote?.id) + 1)} of {stickyNotePages.length}. Notes are stored separately from the published course book.</small>
          </article>
        </section>}

      </>}
      {selectedCourse && selectedCourse.status !== "Draft" && (builderMode === "ai-guided" || builderMode === "ai-full") && <div className="ts-published-lock ts-published-lock-panel"><strong>Published course · Editing is locked</strong><p>Unpublish this course before changing its syllabus, chapters, lessons or AI-generated content.</p><button type="button" className="ts-secondary" disabled={busy} onClick={() => void changeCourseStatus(selectedCourse, "unpublish")}>Unpublish course</button></div>}
      {selectedCourse && selectedCourse.status === "Draft" && (builderMode === "ai-guided" || builderMode === "ai-full") && <div className="ts-ai-generator-slot" style={{ display: builderPanel === "index" ? "block" : "none" }} aria-hidden={builderPanel !== "index"}>
        <div className="ts-ai-workspace">
          <button type="button" className="ts-text-button" onClick={() => { setBuilderMode("choose"); setBuilderPanel("mode"); }}>← Back to course-building choices</button>
          <CourseGenerationStudio
            key={selectedCourseId}
            courseId={selectedCourseId}
            tenantId={tenant.id}
            courseTitle={selectedCourse.title}
            creationMode={builderMode === "ai-guided" ? "guided" : "full"}
            initialSourceMode={builderMode === "ai-guided" ? "hybrid" : "topic"}
            onSaved={() => loadContent(selectedCourseId, tenant.id)}
            onOpenDocument={() => { void loadContent(selectedCourseId, tenant.id).then(() => setTab("courses")).catch(cause => setError(cause instanceof Error ? cause.message : "Could not open the A4 course document.")); }}
          />
        </div>
      </div>}
        </div>
      </div>
    </section>}

    {tab === "virtual-teacher" && <section className="ts-page"><div className="ts-section-heading"><div><p className="ts-kicker">YOUR DIGITAL PRESENCE</p><h2>Virtual teacher</h2><p>This is where your personalised teaching avatar will be configured.</p></div></div><TeacherAvatarStudio defaultName={me?.displayName || ""} tenantId={tenant.id} publishedCourses={courses.filter(course => course.status === "Published")} onOpenCourseBuilder={courseId => { setSelectedCourseId(courseId); setTab("builder"); setBuilderPanel("content"); setBuilderMode("manual"); void loadContent(courseId, tenant.id).catch(cause => setError(cause instanceof Error ? cause.message : "Could not open this course in Course Builder.")); }}/></section>}
    <footer className="ts-footer">Virtual Teacher · Your courses remain under your control. Review lesson content before publishing.</footer>
  </main>;
}
