"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";

type Tenant = { id: string; name: string; role: string };
type Course = { id: string; title: string; description: string; status: string };
type Chapter = { id: string; title: string; description: string; sequence: number };
type Lesson = { id: string; title: string; description: string; content: string; contentType: string; sequence: number; durationMinutes: number | null; isPublished: boolean };
type Me = { email?: string; displayName?: string; role?: string };
const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
const TEACHER_COURSES_API = "/api/v1/tenant/teacher/courses";

async function getCsrfToken(): Promise<string> {
  const response = await fetch(API + "/api/v1/auth/csrf", { credentials: "include", cache: "no-store" });
  const data = await response.json().catch(() => null);
  if (!response.ok || !data?.requestToken) throw new Error("Could not obtain the security token. Refresh and try again.");
  return data.requestToken as string;
}

async function api<T>(path: string, tenantId?: string, method = "GET", body?: unknown): Promise<T> {
  const headers = new Headers();
  if (tenantId) headers.set("X-Tenant-Id", tenantId);
  if (body !== undefined) headers.set("Content-Type", "application/json");
  if (method !== "GET" && method !== "HEAD") headers.set("X-CSRF-TOKEN", await getCsrfToken());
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

export default function TeacherDashboard() {
  const router = useRouter();
  const [me, setMe] = useState<Me | null>(null);
  const [tenant, setTenant] = useState<Tenant | null>(null);
  const [courses, setCourses] = useState<Course[]>([]);
  const [availableCourses, setAvailableCourses] = useState<Course[]>([]);
  const [chapterTitle, setChapterTitle] = useState("");
  const [chapterDescription, setChapterDescription] = useState("");
  const [lessonTitle, setLessonTitle] = useState("");
  const [lessonDescription, setLessonDescription] = useState("");
  const [lessonContent, setLessonContent] = useState("");
  const [lessonDuration, setLessonDuration] = useState("10");
  const [editingLessonId, setEditingLessonId] = useState("");
  const [selectedCourseId, setSelectedCourseId] = useState("");
  const [chapters, setChapters] = useState<Chapter[]>([]);
  const [selectedChapterId, setSelectedChapterId] = useState("");
  const [lessons, setLessons] = useState<Lesson[]>([]);
  const [syllabus, setSyllabus] = useState("");
  const [courseSearch, setCourseSearch] = useState("");
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  const contentBase = selectedCourseId ? `${TEACHER_COURSES_API}/${selectedCourseId}/content` : "";
  const selectedCourse = useMemo(() => courses.find(course => course.id === selectedCourseId) ?? null, [courses, selectedCourseId]);
  const filteredCourses = useMemo(() => courses.filter(course =>
    `${course.title} ${course.description}`.toLowerCase().includes(courseSearch.toLowerCase())
  ), [courses, courseSearch]);

  const loadCourseContent = useCallback(async (courseId: string, tenantId: string) => {
    const content = `/api/v1/tenant/teacher/courses/${courseId}/content`;
    const chapterData = await api<Chapter[]>(content + "/chapters", tenantId);
    setChapters(chapterData);
    const firstChapterId = chapterData[0]?.id ?? "";
    setSelectedChapterId(firstChapterId);
    if (firstChapterId) {
      setLessons(await api<Lesson[]>(content + `/chapters/${firstChapterId}/lessons`, tenantId));
    } else {
      setLessons([]);
    }
  }, []);

  const loadWorkspace = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      const currentUser = await api<Me>("/api/v1/me");
      setMe(currentUser);
      if (currentUser.role !== "Teacher") {
        setTenant(null);
        setError(currentUser.role
          ? `This account has the ${currentUser.role} role. Sign in with a Teacher account to open this workspace.`
          : "Your account does not have a Teacher role.");
        return;
      }
      const memberships = await api<Tenant[]>("/api/v1/tenants");
      const teacherTenant = memberships.find(item => item.role === "Teacher");
      if (!teacherTenant) {
        setTenant(null);
        setError("Your Teacher account is not connected to an institution yet. Ask the institution Owner or Admin to add you as a Teacher.");
        return;
      }
      const context = await api<{ role: string }>("/api/v1/tenant/context", teacherTenant.id);
      if (context.role !== "Teacher") throw new Error("The selected institution does not grant Teacher access.");
      setTenant(teacherTenant);
      const [courseData, availableData] = await Promise.all([
        api<Course[]>(TEACHER_COURSES_API, teacherTenant.id),
        api<Course[]>(TEACHER_COURSES_API + "/available", teacherTenant.id)
      ]);
      setCourses(courseData);
      setAvailableCourses(availableData);
      const firstCourseId = courseData[0]?.id ?? "";
      setSelectedCourseId(firstCourseId);
      if (firstCourseId) await loadCourseContent(firstCourseId, teacherTenant.id);
      else { setChapters([]); setLessons([]); setSelectedChapterId(""); }
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not load the Teacher workspace.");
    } finally {
      setLoading(false);
    }
  }, [loadCourseContent]);

  useEffect(() => { void Promise.resolve().then(() => loadWorkspace()); }, [loadWorkspace]);

  async function addCourseToMyTeaching(courseId: string) {
    if (!tenant) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(TEACHER_COURSES_API + "/" + courseId + "/self-assign", tenant.id, "POST", {});
      const [mine, available] = await Promise.all([
        api<Course[]>(TEACHER_COURSES_API, tenant.id),
        api<Course[]>(TEACHER_COURSES_API + "/available", tenant.id)
      ]);
      setCourses(mine); setAvailableCourses(available);
      await selectCourse(courseId);
      setNotice("Course added to your teaching list.");
    } catch (cause) { setError(cause instanceof Error ? cause.message : "Could not add this course."); }
    finally { setBusy(false); }
  }

  async function removeCourseFromMyTeaching(courseId: string) {
    if (!tenant) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(TEACHER_COURSES_API + "/" + courseId + "/self-assign", tenant.id, "DELETE");
      const [mine, available] = await Promise.all([api<Course[]>(TEACHER_COURSES_API, tenant.id), api<Course[]>(TEACHER_COURSES_API + "/available", tenant.id)]);
      setCourses(mine); setAvailableCourses(available); setSelectedCourseId(""); setChapters([]); setLessons([]); setSelectedChapterId("");
      setNotice("Course removed from your teaching list. Its content remains in the institution.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not remove this course."); }
    finally { setBusy(false); }
  }

  async function createChapter() {
    if (!tenant || !selectedCourseId || !chapterTitle.trim()) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(contentBase + "/chapters", tenant.id, "POST", { title: chapterTitle, description: chapterDescription, sequence: chapters.reduce((m, x) => Math.max(m, x.sequence), 0) + 1 });
      setChapterTitle(""); setChapterDescription("");
      await loadCourseContent(selectedCourseId, tenant.id); setNotice("Chapter created.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not create chapter."); }
    finally { setBusy(false); }
  }

  function editLesson(lesson: Lesson) {
    setEditingLessonId(lesson.id); setLessonTitle(lesson.title); setLessonDescription(lesson.description || "");
    setLessonContent(lesson.content || ""); setLessonDuration(String(lesson.durationMinutes ?? 10));
  }

  async function saveLesson() {
    if (!tenant || !selectedCourseId || !selectedChapterId || !lessonTitle.trim()) return;
    setBusy(true); setError(""); setNotice("");
    try {
      const sequence = editingLessonId ? (lessons.find(x => x.id === editingLessonId)?.sequence ?? lessons.length + 1) : lessons.reduce((m, x) => Math.max(m, x.sequence), 0) + 1;
      const payload = { title: lessonTitle, description: lessonDescription, content: lessonContent, contentType: "Text", sequence, durationMinutes: Number(lessonDuration) || 0 };
      const path = contentBase + "/chapters/" + selectedChapterId + "/lessons";
      const wasEditing = Boolean(editingLessonId);
      if (wasEditing) await api(path + "/" + editingLessonId, tenant.id, "PUT", payload);
      else await api(path, tenant.id, "POST", payload);
      setEditingLessonId(""); setLessonTitle(""); setLessonDescription(""); setLessonContent(""); setLessonDuration("10");
      setLessons(await api<Lesson[]>(path, tenant.id)); setNotice(wasEditing ? "Lesson updated." : "Lesson draft created.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not save lesson."); }
    finally { setBusy(false); }
  }

  async function selectCourse(courseId: string) {
    if (!tenant) return;
    setSelectedCourseId(courseId);
    setSelectedChapterId("");
    setChapters([]);
    setLessons([]);
    setError("");
    if (courseId) {
      try { await loadCourseContent(courseId, tenant.id); }
      catch (cause) { setError(cause instanceof Error ? cause.message : "Could not load course content."); }
    }
  }

  async function selectChapter(chapterId: string) {
    setSelectedChapterId(chapterId);
    setLessons([]);
    if (!tenant || !selectedCourseId || !chapterId) return;
    try {
      setLessons(await api<Lesson[]>(contentBase + `/chapters/${chapterId}/lessons`, tenant.id));
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not load lessons.");
    }
  }

  async function buildOutline() {
    if (!tenant || !selectedCourseId) return;
    if (!syllabus.trim()) { setError("Enter at least one topic, with one chapter or topic per line."); return; }
    setBusy(true); setError(""); setNotice("");
    try {
      const preview = await api<{
        provider: string;
        isAiGenerated: boolean;
        requiresTeacherReview: boolean;
        chapters: { title: string; description: string; sequence: number; lessons: { title: string; description: string; content: string; contentType: string; sequence: number; durationMinutes: number }[] }[];
      }>(`${TEACHER_COURSES_API}/${selectedCourseId}/outline-preview`, tenant.id, "POST", {
        syllabusText: syllabus,
        targetAudience: "Learners enrolled in this course"
      });
      const existing = await api<Chapter[]>(contentBase + "/chapters", tenant.id);
      let sequence = existing.reduce((max, chapter) => Math.max(max, chapter.sequence), 0);
      for (const draftChapter of preview.chapters) {
        sequence += 1;
        const chapter = await api<Chapter>(contentBase + "/chapters", tenant.id, "POST", {
          title: draftChapter.title, description: draftChapter.description, sequence
        });
        for (const draftLesson of draftChapter.lessons) {
          await api<Lesson>(contentBase + `/chapters/${chapter.id}/lessons`, tenant.id, "POST", {
            title: draftLesson.title,
            description: draftLesson.description,
            content: draftLesson.content,
            contentType: draftLesson.contentType,
            sequence: draftLesson.sequence,
            durationMinutes: draftLesson.durationMinutes
          });
        }
      }
      setSyllabus("");
      await loadCourseContent(selectedCourseId, tenant.id);
      setNotice(`Created ${preview.chapters.length} chapter(s) and editable lesson drafts using the ${preview.provider} outline provider. AI generation is not enabled yet; teacher review is required before publication.`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not create the course outline. Check the course and try again.");
      await loadCourseContent(selectedCourseId, tenant.id).catch(() => undefined);
    } finally {
      setBusy(false);
    }
  }

  async function toggleLessonPublication(lesson: Lesson) {
    if (!tenant || !selectedChapterId) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(contentBase + `/chapters/${selectedChapterId}/lessons/${lesson.id}/publication`, tenant.id, "PUT", { isPublished: !lesson.isPublished });
      setLessons(await api<Lesson[]>(contentBase + `/chapters/${selectedChapterId}/lessons`, tenant.id));
      setNotice(lesson.isPublished ? "Lesson unpublished." : "Lesson published.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not update lesson publication.");
    } finally { setBusy(false); }
  }

  async function signOut() {
    try { await api("/api/v1/auth/logout", undefined, "POST", {}); }
    finally { router.push("/"); }
  }

  if (loading) return <main className="teacher-dashboard"><div className="teacher-loading">Loading your Teacher workspace…</div></main>;

  if (!tenant) return <main className="teacher-dashboard">
    <header className="teacher-topbar"><Link href="/" className="teacher-brand">VT</Link><div><span>VIRTUAL TEACHER</span><strong>Teacher workspace</strong></div></header>
    <section className="teacher-empty panel"><p className="eyebrow">ACCOUNT ACCESS</p><h1>Teacher workspace unavailable</h1><p>{error || "Sign in with your Teacher account."}</p><div className="teacher-actions"><Link href="/teacher/login" className="teacher-primary-link">Teacher sign in / register</Link><button onClick={() => void loadWorkspace()} className="teacher-secondary-button">Try again</button></div></section>
  </main>;

  return <main className="teacher-dashboard">
    <header className="teacher-topbar">
      <Link href="/" className="teacher-brand">VT</Link>
      <div className="teacher-brand-copy"><span>VIRTUAL TEACHER · EDUCATOR STUDIO</span><strong>Teacher Workspace</strong></div>
      <nav><Link href="/courses">Course catalogue</Link><Link href="/student">Student view</Link><button onClick={() => void signOut()}>Sign out</button></nav>
    </header>

    <section className="teacher-hero">
      <div><p className="eyebrow">YOUR TEACHING STUDIO</p><h1>Build lessons that feel <span>human.</span></h1><p>Organise your assigned courses, prepare lesson content, and review every draft before learners see it.</p><div className="teacher-welcome">{me?.displayName || me?.email || "Teacher"} · {tenant.name}</div></div>
      <div className="teacher-hero-art" aria-hidden="true"><div className="teacher-orbit orbit-one"/><div className="teacher-orbit orbit-two"/><div className="teacher-avatar-mark">VT</div><span>TEACH · CREATE · INSPIRE</span></div>
    </section>

    {error && <p className="teacher-alert error-banner" role="alert">{error}</p>}
    {notice && <p className="teacher-alert notice-banner" role="status">{notice}</p>}

    <section className="teacher-stats">
      <article><span>ASSIGNED COURSES</span><strong>{courses.length}</strong><small>Courses connected to your account</small></article>
      <article><span>CHAPTERS</span><strong>{chapters.length}</strong><small>In the selected course</small></article>
      <article><span>LESSONS</span><strong>{lessons.length}</strong><small>In the selected chapter</small></article>
    </section>

    <section className="teacher-work-grid">
      <article className="panel teacher-course-panel">
        <div className="teacher-section-heading"><div><p className="eyebrow">MY CLASSROOM</p><h2>Assigned courses</h2></div><span className="teacher-count">{courses.length}</span></div>
        <label className="teacher-search">Search your courses<input value={courseSearch} onChange={event => setCourseSearch(event.target.value)} placeholder="Search by course title…" /></label>
        {availableCourses.length > 0 && <div className="teacher-discover"><h3>Find an institution course</h3><p className="teacher-muted">Choose which course you want to teach. Owner/Admin grants your Teacher access; you select the courses you work on.</p>{availableCourses.filter(course => (course.title + " " + course.description).toLowerCase().includes(courseSearch.toLowerCase())).map(course => <div className="teacher-available-course" key={course.id}><div><strong>{course.title}</strong><small>{course.description || "No description"} · {course.status}</small></div><button disabled={busy} onClick={() => void addCourseToMyTeaching(course.id)}>Add to my courses</button></div>)}</div>}
        {filteredCourses.length ? <div className="teacher-course-list">{filteredCourses.map(course =>
          <button key={course.id} className={course.id === selectedCourseId ? "teacher-course-item active" : "teacher-course-item"} onClick={() => void selectCourse(course.id)}>
            <span className="teacher-course-icon">▤</span><span><strong>{course.title}</strong><small>{course.description || "No course description yet"}</small></span><em>{course.status}</em>
          </button>
        )}</div> : <p className="teacher-muted">No courses in your teaching list yet. Browse the institution courses above and add the ones you want to teach.</p>}
      </article>

      <article className="panel teacher-course-detail">
        <p className="eyebrow">COURSE CONTENT</p>
        <div className="teacher-course-title-row"><h2>{selectedCourse?.title || "Select an assigned course"}</h2>{selectedCourse && <button className="teacher-remove-course" disabled={busy} onClick={() => void removeCourseFromMyTeaching(selectedCourse.id)}>Remove from my courses</button>}</div>
        <p className="teacher-muted">{selectedCourse?.description || "Choose a course to view and prepare its chapters and lessons."}</p>
        {selectedCourse && <div className="teacher-content-editor">
          <div className="teacher-section-heading"><h3>Course structure</h3><span className="teacher-count">{chapters.length} chapters</span></div>
          {chapters.length ? <label className="teacher-search">Choose a chapter<select value={selectedChapterId} onChange={event => void selectChapter(event.target.value)}><option value="">Select chapter</option>{chapters.map(chapter => <option key={chapter.id} value={chapter.id}>{chapter.sequence}. {chapter.title}</option>)}</select></label> : <p className="teacher-muted">This course has no chapters yet. Create one below or use the outline builder.</p>}
          <div className="teacher-inline-form"><h3>Create chapter</h3><input value={chapterTitle} onChange={event => setChapterTitle(event.target.value)} placeholder="Chapter title" /><input value={chapterDescription} onChange={event => setChapterDescription(event.target.value)} placeholder="Chapter description (optional)" /><button disabled={busy || !chapterTitle.trim()} onClick={() => void createChapter()}>Add chapter</button></div>
          {selectedChapterId && <div className="teacher-lesson-list">{lessons.map(lesson =>
            <article className="teacher-lesson-item" key={lesson.id}><div><strong>{lesson.title}</strong><p>{lesson.description || "No description"} · {lesson.durationMinutes ?? 10} min</p><span className={lesson.isPublished ? "teacher-status published" : "teacher-status"}>{lesson.isPublished ? "Published" : "Draft · not visible to students"}</span></div><div className="teacher-lesson-actions"><button disabled={busy} onClick={() => editLesson(lesson)}>Edit</button><button disabled={busy} onClick={() => void toggleLessonPublication(lesson)}>{lesson.isPublished ? "Unpublish" : "Publish lesson"}</button></div></article>
          )}{lessons.length === 0 && <p className="teacher-muted">No lessons in this chapter yet.</p>}
            <div className="teacher-inline-form"><h3>{editingLessonId ? "Edit lesson" : "Create lesson draft"}</h3><input value={lessonTitle} onChange={event => setLessonTitle(event.target.value)} placeholder="Lesson title" /><input value={lessonDescription} onChange={event => setLessonDescription(event.target.value)} placeholder="Learning objective / description" /><textarea rows={6} value={lessonContent} onChange={event => setLessonContent(event.target.value)} placeholder="Write lesson explanation, notes, examples and activities…" /><input type="number" min="0" max="1440" value={lessonDuration} onChange={event => setLessonDuration(event.target.value)} aria-label="Duration in minutes" /><div className="teacher-lesson-actions"><button disabled={busy || !lessonTitle.trim()} onClick={() => void saveLesson()}>{editingLessonId ? "Save changes" : "Create lesson"}</button>{editingLessonId && <button disabled={busy} onClick={() => { setEditingLessonId(""); setLessonTitle(""); setLessonDescription(""); setLessonContent(""); }}>Cancel</button>}</div></div>
          </div>}
        </div>}
      </article>
    </section>

    <section className="panel teacher-generator">
      <div className="teacher-generator-heading"><div><p className="eyebrow">COURSE DESIGN WORKBENCH</p><h2>Build a course outline</h2><p>Paste your syllabus or list chapter topics. The builder creates editable chapter and lesson drafts inside the selected course.</p></div><div className="teacher-generator-symbol">✦</div></div>
      <label className="teacher-search">Chapter topics · one topic per line<textarea rows={7} value={syllabus} onChange={event => setSyllabus(event.target.value)} placeholder={"1. Introduction to the subject\n2. Core concepts and terminology\n3. Practical applications\n4. Review and assessment"} /></label>
      <div className="teacher-generator-footer"><span>Creates unpublished lesson drafts. Teacher review is required before publication.</span><button disabled={busy || !selectedCourseId || !syllabus.trim()} onClick={() => void buildOutline()}>{busy ? "Building outline…" : "Create editable outline"} <span>→</span></button></div>
      <p className="teacher-disclaimer">Current version: local template-based outline builder. It does not yet call an AI model or generate a teacher avatar. The AI course-generation provider will be connected in the next backend increment.</p>
    </section>

    <section className="teacher-next-steps"><div><p className="eyebrow">COMING INTO THE TEACHER STUDIO</p><h2>Your virtual teacher journey</h2></div><div className="teacher-roadmap"><article><span>01</span><strong>Teacher profile</strong><small>Profile and teaching preferences</small></article><article><span>02</span><strong>Media & avatar setup</strong><small>Consented photo and video upload</small></article><article><span>03</span><strong>AI course generation</strong><small>Syllabus, notes and assessments</small></article><article><span>04</span><strong>Review & publish</strong><small>Teacher approval and student release</small></article></div></section>
    <footer className="teacher-footer">Virtual Teacher · Educator Studio · Course drafts remain under teacher control.</footer>
  </main>;
}
