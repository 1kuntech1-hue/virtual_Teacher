"use client";

import { useEffect, useState } from "react";
import Link from "next/link";

const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
type Course = {
  id: string; title: string; description: string; institution: string; teacher: string;
  chapterCount: number; lessonCount: number;
};
type CourseDetail = Course & { chapters: { id: string; title: string; description: string; sequence: number; lessons: { id: string; title: string; durationMinutes: number | null }[] }[] };

export default function CourseCatalogue() {
  const [courses, setCourses] = useState<Course[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [active, setActive] = useState<CourseDetail | null>(null);
  const [busy, setBusy] = useState("");
  const [message, setMessage] = useState("");

  useEffect(() => {
    let cancelled = false;
    fetch(API + "/api/v1/courses", { cache: "no-store" })
      .then(async response => {
        const data = await response.json().catch(() => null);
        if (!response.ok) throw new Error(data?.detail ?? "Could not load published courses.");
        if (!cancelled) setCourses(data as Course[]);
      })
      .catch(reason => { if (!cancelled) setError(reason instanceof Error ? reason.message : "Could not load courses."); })
      .finally(() => { if (!cancelled) setLoading(false); });
    return () => { cancelled = true; };
  }, []);

  async function showDetails(course: Course) {
    setMessage("");
    if (active?.id === course.id) { setActive(null); return; }
    try {
      const response = await fetch(API + "/api/v1/courses/" + course.id, { cache: "no-store" });
      const data = await response.json().catch(() => null);
      if (!response.ok) throw new Error(data?.detail ?? "Course details are unavailable.");
      setActive(data as CourseDetail);
    } catch (reason) {
      setMessage(reason instanceof Error ? reason.message : "Could not load course details.");
    }
  }

  async function enrol(course: Course) {
    setBusy(course.id); setMessage("");
    try {
      const tokenResponse = await fetch(API + "/api/v1/auth/csrf", { credentials: "include", cache: "no-store" });
      const tokenData = await tokenResponse.json().catch(() => null);
      if (!tokenResponse.ok || !tokenData?.requestToken) throw new Error("Could not initialise secure enrolment. Please refresh and try again.");
      const response = await fetch(API + "/api/v1/courses/" + course.id + "/enrol", {
        method: "POST", credentials: "include", headers: { "X-CSRF-TOKEN": tokenData.requestToken }
      });
      const data = await response.json().catch(() => null);
      if (response.status === 401) throw new Error("Please sign in with your student account before enrolling.");
      if (!response.ok) throw new Error(data?.error ?? data?.detail ?? "Enrolment failed.");
      setMessage("You are enrolled in " + course.title + ". Open My Learning to continue.");
    } catch (reason) {
      setMessage(reason instanceof Error ? reason.message : "Enrolment failed.");
    } finally { setBusy(""); }
  }

  return <main className="public-page"><section className="public-card public-card-wide catalogue-card">
    <Link className="public-brand" href="/">← Virtual Teacher</Link>
    <p className="eyebrow">LEARN WITH A VIRTUAL TEACHER</p>
    <h1>Explore courses</h1>
    <p>Discover courses published by instructors and institutions. Enrol with your student account to add a course to My Learning.</p>
    {message && <p className="public-success" role="status">{message}</p>}
    {error && <p className="public-error" role="alert">{error}</p>}
    {loading ? <p className="panel-muted">Loading published courses…</p> :
      courses.length === 0 ? <div className="catalogue-empty"><h2>No published courses yet</h2><p>When a teacher or institution publishes a course, it will appear here. Draft courses remain private until published.</p></div> :
      <div className="catalogue-grid">{courses.map(course => <article className="catalogue-course" key={course.id}>
        <p className="eyebrow">{course.institution}</p><h2>{course.title}</h2>
        <p>{course.description || "Course description will be provided by the instructor."}</p>
        <p className="catalogue-meta">Instructor: {course.teacher}</p>
        <p className="catalogue-meta">{course.chapterCount} chapters · {course.lessonCount} published lessons</p>
        <div className="catalogue-actions">
          <button type="button" className="secondary-button" onClick={() => void showDetails(course)}>{active?.id === course.id ? "Hide details" : "Course details"}</button>
          <button type="button" className="auth-primary" disabled={busy === course.id} onClick={() => void enrol(course)}>{busy === course.id ? "Enrolling…" : "Enrol now"}</button>
        </div>
        {active?.id === course.id && <div className="catalogue-detail">
          <h3>Course outline</h3>
          {active.chapters.length === 0 ? <p>No chapters have been added yet.</p> : active.chapters.map(chapter => <div key={chapter.id}>
            <strong>{chapter.sequence}. {chapter.title}</strong>
            {chapter.lessons.length ? <ul>{chapter.lessons.map(lesson => <li key={lesson.id}>{lesson.title}{lesson.durationMinutes ? " · " + lesson.durationMinutes + " min" : ""}</li>)}</ul> : <p>No published lessons in this chapter yet.</p>}
          </div>)}
        </div>}
      </article>)}</div>}
    <div className="public-links"><Link href="/student">My Learning</Link><Link href="/">Sign in / Create account</Link></div>
  </section></main>;
}
