"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import type { FormEvent } from "react";

type AvatarProfile = {
  id: string;
  displayName: string;
  teachingLanguage: string;
  status: string;
  consentVersion: string | null;
  consentGrantedAtUtc: string | null;
  consentRevokedAtUtc: string | null;
  consentActive: boolean;
};
type AvatarMedia = {
  id: string;
  originalFileName: string;
  mediaType: string;
  contentType: string;
  sizeBytes: number;
  status: string;
  uploadedAtUtc: string;
};
type AvatarJob = {
  id: string;
  mediaId: string | null;
  jobType: string;
  provider: string;
  status: string;
  message: string;
  createdAtUtc: string;
};
type AvatarState = {
  profile: AvatarProfile | null;
  media: AvatarMedia[];
  jobs: AvatarJob[];
  consentVersion: string;
};
type PublishedCourse = { id: string; title: string; description: string; status: string };
type CourseChapter = { id: string; title: string; description: string; sequence: number };
type CourseLesson = {
  id: string;
  chapterId: string;
  title: string;
  description: string;
  content: string;
  durationMinutes: number | null;
  isPublished: boolean;
  sequence: number;
};
type TeachingBoardAction = { action: "write_text" | "draw_diagram" | "show_formula" | "show_code" | "highlight" | "clear_board" | "show_image"; title: string; content: string; visualBrief: string; language: string | null };
type TeachingSegment = { sequence: number; purpose: string; spokenText: string; expression: string; gesture: string; gazeTarget: string; headMovement: string; handGesture: string; bodyMovement: string; gestureIntensity: string; boardInteraction: string; boardActions: TeachingBoardAction[]; checkUnderstanding: boolean };
type AvatarEngineOption = { id: string; name: string; description: string; capabilities: string[]; sourceModes: string; hardware: string; languageNote: string; licenseNote: string; tier: "full-motion" | "lip-sync" | "research"; available: boolean; };
type TeachingPlan = { provider: string; model: string; courseTitle: string; lessonTitle: string; teachingGoal: string; omittedMaterial: string[]; segments: TeachingSegment[]; closingQuestion: string; requiresTeacherReview: boolean };
type AvailableModels = { models: { name: string }[] };


const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
const AI_API = (process.env.NEXT_PUBLIC_AI_API_URL ?? "http://localhost:8001").replace(/\/$/, "");
const BASE = "/api/v1/teacher/avatar";
const COURSE_BASE = "/api/v1/tenant/teacher/courses";
const DEFAULT_TEACHING_INSTRUCTIONS = `Teach the student; do not read the published lesson word for word. First understand the complete lesson and identify its essential concepts, learning objectives, important facts, and likely misconceptions. Omit administrative wording, repetition, generic filler, and material students can read independently, but never omit essential definitions, formulas, rules, caveats, or safety warnings. Explain one concept at a time in natural spoken language. Use multiple genuinely different examples for difficult concepts, including simple, worked, practical, and real-world examples where appropriate. If the student struggles, explain again in a different way with an analogy or simpler demonstration. Use the smart board when a diagram, formula, code example, comparison, or step-by-step visual will improve understanding. Match facial expression and gesture cues to the teaching moment. Ask short questions to check understanding. Keep the published lesson as the factual source of truth and never invent facts.`;
const AVATAR_ENGINES: AvatarEngineOption[] = [
  { id: "longcat-avatar-1.6", name: "LongCat-Video-Avatar 1.6", description: "Full audio-driven character animation with coordinated facial expression, head and body movement; best first full-motion candidate to benchmark.", capabilities: ["Lip sync", "Facial expression", "Head movement", "Body movement", "Full-body motion"], sourceModes: "Image + audio; video continuation workflows", hardware: "High-end GPU; large model and disk footprint. Colab GPU availability and VRAM must be checked.", languageNote: "English and Chinese are documented; test Hindi audio before choosing.", licenseNote: "MIT model licence; check dependency licences too.", tier: "full-motion", available: false },
  { id: "longcat-avatar-1.5", name: "LongCat-Video-Avatar 1.5", description: "Earlier full-motion release with audio-driven facial, head, upper-body and full-body animation.", capabilities: ["Lip sync", "Facial expression", "Head movement", "Body movement", "Hand/body motion"], sourceModes: "Image + audio; video-to-video / continuation", hardware: "High-end GPU; large model and disk footprint.", languageNote: "Whisper-based audio encoder; test Hindi pronunciation and timing.", licenseNote: "MIT model licence; verify all dependencies.", tier: "full-motion", available: false },
  { id: "infinitetalk", name: "InfiniteTalk", description: "Connected audio-driven video renderer. Uses a teacher portrait and speech audio to generate synchronized lips, facial expression, head movement and posture.", capabilities: ["Lip sync", "Facial expression", "Head movement", "Body posture"], sourceModes: "Teacher portrait + speech audio", hardware: "Wan 2.1 14B pipeline; INT8 quantization and CPU offload enabled. A larger Colab GPU is strongly preferred.", languageNote: "Upstream uses a Chinese Wav2Vec2 encoder. Benchmark Hindi and English before production.", licenseNote: "Apache-2.0 model repository; verify dependency licences before commercial use.", tier: "full-motion", available: true },
  { id: "echomimic-v3", name: "EchoMimicV3", description: "Unified multimodal human-animation research model; benchmark its portrait and body-motion tasks against our teaching needs.", capabilities: ["Audio-driven facial animation", "Head movement", "Human/body animation tasks"], sourceModes: "Model-specific image/audio/video tasks; verify exact workflow", hardware: "GPU required; published setup and VRAM needs vary by task.", languageNote: "Test Hindi audio; do not assume multilingual performance.", licenseNote: "Apache-2.0 repository licence; verify checkpoint terms.", tier: "full-motion", available: false },
  { id: "musetalk", name: "MuseTalk 1.5", description: "Fast lip-sync-focused baseline. It does not provide the complete expressive hand/body teaching performance we want by itself.", capabilities: ["Lip sync", "Limited face-region animation"], sourceModes: "Portrait/video + generated audio", hardware: "GPU recommended; much lighter than full video-generation models.", languageNote: "Test each target language and voice.", licenseNote: "MIT code; verify model weights and dependency licences.", tier: "lip-sync", available: false },
  { id: "latentsync", name: "LatentSync", description: "Diffusion-based lip synchronization baseline for comparing mouth accuracy, not a complete full-body teacher.", capabilities: ["Lip sync", "Face-region animation"], sourceModes: "Video + audio", hardware: "GPU required; VRAM depends on version and resolution.", languageNote: "Test target languages with the same audio benchmark.", licenseNote: "Check the exact version and checkpoint licence before production.", tier: "lip-sync", available: false },
  { id: "aura", name: "Kyutai AURA", description: "Research talking-head option for real-time-style facial animation; not a full hand/body teaching solution.", capabilities: ["Talking-head animation", "Facial movement"], sourceModes: "Audio-driven talking head", hardware: "GPU required; benchmark the available checkpoint.", languageNote: "Verify target language support.", licenseNote: "Non-commercial model licence; research/testing only unless separate commercial rights are obtained.", tier: "research", available: false }
];
const CONSENT_COPY = "I confirm that I own this photo/video or have permission to use it. I explicitly consent to Virtual Teacher storing this media in private application storage and using it to create a synthetic teaching avatar and lesson videos after an avatar-generation provider is configured. I understand that I can revoke this consent and delete my uploaded media.";

async function securityToken(): Promise<string> {
  const response = await fetch(API + "/api/v1/auth/csrf", { credentials: "include", cache: "no-store" });
  const data = await response.json().catch(() => null);
  if (!response.ok || !data?.requestToken) throw new Error("Could not obtain a security token. Refresh and try again.");
  return data.requestToken as string;
}

async function request<T>(path: string, method = "GET", body?: unknown, tenantId?: string): Promise<T> {
  const headers = new Headers();
  if (tenantId) headers.set("X-Tenant-Id", tenantId);
  if (body !== undefined) headers.set("Content-Type", "application/json");
  if (method !== "GET" && method !== "HEAD") headers.set("X-CSRF-TOKEN", await securityToken());
  const response = await fetch(API + path, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
    credentials: "include", cache: "no-store"
  });
  const data = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) {
    const validation = data?.errors ? Object.values(data.errors).flat().join(" ") : "";
    throw new Error(data?.error || data?.detail || validation || data?.title || "Request failed (" + response.status + ")");
  }
  return data as T;
}

function formatSize(bytes: number): string {
  if (bytes < 1024 * 1024) return Math.round(bytes / 1024) + " KB";
  return (bytes / (1024 * 1024)).toFixed(1) + " MB";
}

export default function TeacherAvatarStudio({
  defaultName,
  tenantId,
  publishedCourses,
  onOpenCourseBuilder
}: {
  defaultName: string;
  tenantId: string;
  publishedCourses: PublishedCourse[];
  onOpenCourseBuilder: (courseId: string) => void;
}) {
  const [state, setState] = useState<AvatarState | null>(null);
  const [displayName, setDisplayName] = useState(defaultName);
  const [language, setLanguage] = useState("English");
  const [mediaType, setMediaType] = useState<"photo" | "video">("photo");
  const [file, setFile] = useState<File | null>(null);
  const [previewUrl, setPreviewUrl] = useState("");
  const [consentChecked, setConsentChecked] = useState(false);
  const [selectedCourseId, setSelectedCourseId] = useState("");
  const [courseChapters, setCourseChapters] = useState<CourseChapter[]>([]);
  const [courseLessons, setCourseLessons] = useState<CourseLesson[]>([]);
  const [selectedLessonId, setSelectedLessonId] = useState("");
  const [availableModels, setAvailableModels] = useState<string[]>([]);
  const [selectedModel, setSelectedModel] = useState("");
  const [selectedAvatarEngine, setSelectedAvatarEngine] = useState("infinitetalk");
  const [modelLoading, setModelLoading] = useState(true);
  const [modelError, setModelError] = useState("");
  const [teacherInstructions, setTeacherInstructions] = useState(DEFAULT_TEACHING_INSTRUCTIONS);
  const [promptLoaded, setPromptLoaded] = useState(false);
  const [teachingPlan, setTeachingPlan] = useState<TeachingPlan | null>(null);
  const [activeTeachingSegment, setActiveTeachingSegment] = useState(0);
  const [activeBoardActionIndex, setActiveBoardActionIndex] = useState(0);
  const [planBusy, setPlanBusy] = useState(false);
  const [renderPortraitFile, setRenderPortraitFile] = useState<File | null>(null);
  const [renderAudioFile, setRenderAudioFile] = useState<File | null>(null);
  const [renderBusy, setRenderBusy] = useState(false);
  const [infinitetalkWorkerStatus, setInfinitetalkWorkerStatus] = useState("checking");
  const [renderVideoUrl, setRenderVideoUrl] = useState("");
  const [renderSeconds, setRenderSeconds] = useState("");
  const [courseLoading, setCourseLoading] = useState(false);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  useEffect(() => {
    let cancelled = false;
    void fetch(AI_API + "/api/v1/avatar/infinitetalk/health", { cache: "no-store" })
      .then(async response => {
        const data = await response.json().catch(() => null);
        if (!response.ok) throw new Error(data?.detail || "Worker status unavailable");
        if (!cancelled) setInfinitetalkWorkerStatus(typeof data?.status === "string" ? data.status : "unavailable");
      })
      .catch(() => { if (!cancelled) setInfinitetalkWorkerStatus("unreachable"); });
    return () => { cancelled = true; };
  }, []);

  const load = useCallback(async () => {
    const data = await request<AvatarState>(BASE);
    setState(data);
    if (data.profile) {
      setDisplayName(data.profile.displayName);
      setLanguage(data.profile.teachingLanguage);
    }
  }, []);

  useEffect(() => {
    let active = true;
    void Promise.resolve().then(() => load())
      .catch(e => { if (active) setError(e instanceof Error ? e.message : "Could not load avatar profile."); })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [load]);

  useEffect(() => {
    let active = true;
    void Promise.resolve().then(() => {
      if (!active) return;
      try {
        const savedEngine = window.localStorage.getItem("vt-avatar-engine");
        const availableEngine = AVATAR_ENGINES.find(engine => engine.id === savedEngine && engine.available);
        setSelectedAvatarEngine(availableEngine?.id ?? "infinitetalk");
      } catch { /* Keep the default candidate for this session. */ }
    });
    return () => { active = false; };
  }, []);

  useEffect(() => {
    let active = true;
    void fetch(AI_API + "/api/v1/models", { cache: "no-store" })
      .then(async response => {
        const data = await response.json().catch(() => null);
        if (!response.ok) throw new Error(data?.detail || "Could not load installed Ollama models.");
        return data as AvailableModels;
      })
      .then(data => {
        if (!active) return;
        const names = (data.models ?? []).map(item => item.name).filter(Boolean);
        setAvailableModels(names);
        try {
          const saved = window.localStorage.getItem("vt-ollama-model") ?? "";
          if (saved && names.includes(saved)) setSelectedModel(saved);
        } catch { /* Manual selection remains available for this session. */ }
        if (!names.length) setModelError("No installed Ollama models were found.");
      })
      .catch(cause => { if (active) setModelError(cause instanceof Error ? cause.message : "Could not connect to the AI service."); })
      .finally(() => { if (active) setModelLoading(false); });
    return () => { active = false; };
  }, []);

  useEffect(() => {
    let active = true;
    void Promise.resolve().then(() => {
      if (!active) return;
      try {
        const saved = window.localStorage.getItem("vt-teaching-instructions");
        if (saved !== null) setTeacherInstructions(saved);
      } catch { /* The default prompt remains editable in this session. */ }
      setPromptLoaded(true);
    });
    return () => { active = false; };
  }, []);

  useEffect(() => {
    if (!promptLoaded) return;
    try { window.localStorage.setItem("vt-teaching-instructions", teacherInstructions); }
    catch { /* Keep prompt edits available for this session. */ }
  }, [teacherInstructions, promptLoaded]);

  useEffect(() => {
    let active = true;
    let url = "";
    void Promise.resolve().then(() => {
      if (!active) return;
      if (file) { url = URL.createObjectURL(file); setPreviewUrl(url); }
      else setPreviewUrl("");
    });
    return () => { active = false; if (url) URL.revokeObjectURL(url); };
  }, [file]);

  useEffect(() => {
    let active = true;
    void Promise.resolve().then(async () => {
      if (!active) return;
      setTeachingPlan(null);
      if (!selectedCourseId || !tenantId) {
        setCourseChapters([]);
        setCourseLessons([]);
        setSelectedLessonIds([]);
        setSelectedLessonId("");
        setCourseLoading(false);
        return;
      }
      setCourseLoading(true);
      setError("");
      try {
        const chapters = await request<CourseChapter[]>(COURSE_BASE + "/" + selectedCourseId + "/content/chapters", "GET", undefined, tenantId);
        const ordered = chapters.sort((a, b) => a.sequence - b.sequence);
        const lessonGroups = await Promise.all(ordered.map(chapter =>
          request<CourseLesson[]>(COURSE_BASE + "/" + selectedCourseId + "/content/chapters/" + chapter.id + "/lessons", "GET", undefined, tenantId)
        ));
        if (!active) return;
        setCourseChapters(ordered);
        const publishedLessons = lessonGroups.flat().filter(lesson => lesson.isPublished).sort((a, b) => a.sequence - b.sequence);
        setCourseLessons(publishedLessons);
        setSelectedLessonId(publishedLessons[0]?.id ?? "");
      } catch (cause) {
        if (active) setError(cause instanceof Error ? cause.message : "Could not load published course lessons.");
      } finally {
        if (active) setCourseLoading(false);
      }
    });
    return () => { active = false; };
  }, [selectedCourseId, tenantId]);

  const selectedCourse = useMemo(
    () => publishedCourses.find(course => course.id === selectedCourseId) ?? null,
    [publishedCourses, selectedCourseId]
  );
  const selectedLesson = useMemo(
    () => courseLessons.find(lesson => lesson.id === selectedLessonId) ?? null,
    [courseLessons, selectedLessonId]
  );
  const currentTeachingSegment = teachingPlan?.segments[activeTeachingSegment] ?? null;
  const currentBoardAction = currentTeachingSegment?.boardActions[activeBoardActionIndex] ?? currentTeachingSegment?.boardActions[0] ?? null;
  const boardDiagramNodes = currentBoardAction?.action === "draw_diagram"
    ? currentBoardAction.content.split(/\s*(?:-->|->|→)\s*/).map(value => value.trim()).filter(Boolean)
    : [];
  const consentActive = state?.profile?.consentActive === true;
  const photoCount = state?.media.filter(item => item.mediaType === "photo").length ?? 0;
  const videoCount = state?.media.filter(item => item.mediaType === "video").length ?? 0;

  async function saveProfile(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true); setError(""); setNotice("");
    try {
      await request(BASE + "/profile", "PUT", { displayName, teachingLanguage: language });
      await load();
      setNotice("Teacher identity saved.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not save profile."); }
    finally { setBusy(false); }
  }

  async function grantConsent() {
    setBusy(true); setError(""); setNotice("");
    try {
      await request(BASE + "/consent", "POST", { consentGiven: true });
      setConsentChecked(false);
      await load();
      setNotice("Consent recorded. You can now upload approved source media.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not record consent."); }
    finally { setBusy(false); }
  }

  async function revokeConsent() {
    if (!window.confirm("Revoke consent? New uploads will be blocked and queued avatar jobs will be stopped. Existing files remain until you delete them.")) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await request(BASE + "/consent/revoke", "POST", {});
      await load();
      setNotice("Consent revoked. No further avatar processing is permitted.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not revoke consent."); }
    finally { setBusy(false); }
  }

  async function uploadMedia(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!file) { setError("Choose a file first."); return; }
    setBusy(true); setError(""); setNotice("");
    try {
      const form = new FormData();
      form.append("file", file);
      form.append("mediaType", mediaType);
      const response = await fetch(API + BASE + "/media", {
        method: "POST",
        headers: { "X-CSRF-TOKEN": await securityToken() },
        body: form,
        credentials: "include",
        cache: "no-store"
      });
      const data = await response.json().catch(() => null);
      if (!response.ok) throw new Error(data?.error || data?.detail || "Upload failed (" + response.status + ")");
      setFile(null);
      const input = document.getElementById("teacher-avatar-file") as HTMLInputElement | null;
      if (input) input.value = "";
      await load();
      setNotice("Source media uploaded to private application storage. It is ready for the avatar-provider integration.");
    } catch (e) { setError(e instanceof Error ? e.message : "Upload failed."); }
    finally { setBusy(false); }
  }

  async function deleteMedia(id: string) {
    if (!window.confirm("Permanently delete this uploaded source file?")) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await request(BASE + "/media/" + id, "DELETE");
      await load();
      setNotice("Source media deleted.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not delete media."); }
    finally { setBusy(false); }
  }

  function chooseLesson(id: string) {
    setSelectedLessonId(id);
    setTeachingPlan(null);
    setActiveTeachingSegment(0);
    setActiveBoardActionIndex(0);
    setRenderVideoUrl(current => { if (current) URL.revokeObjectURL(current); return ""; });
  }

  async function prepareTeachingPlan() {
    if (!selectedCourse || !selectedLesson) {
      setError("Choose a published lesson to prepare its teaching plan.");
      return;
    }
    if (!selectedModel) {
      setError("Choose an installed Ollama model first. Models are never selected automatically.");
      return;
    }
    if (!selectedLesson.content?.trim()) {
      setError("This published lesson has no readable content.");
      return;
    }
    setPlanBusy(true);
    setError("");
    setNotice("");
    setTeachingPlan(null);
    setActiveTeachingSegment(0);
    setActiveBoardActionIndex(0);
    try {
      const response = await fetch(AI_API + "/api/v1/teaching/prepare", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        cache: "no-store",
        body: JSON.stringify({
          courseTitle: selectedCourse.title,
          subject: selectedCourse.title,
          lessonTitle: selectedLesson.title,
          lessonDescription: selectedLesson.description || "",
          lessonContent: selectedLesson.content,
          targetAudience: "General learners",
          learnerLevel: "Beginner",
          teachingLanguage: language,
          teacherInstructions,
          model: selectedModel,
          maxSegments: 12
        })
      });
      const data = await response.json().catch(() => null);
      if (!response.ok) throw new Error(data?.detail || data?.error || "Teaching plan generation failed (" + response.status + ").");
      setTeachingPlan(data as TeachingPlan);
      setNotice("Teaching plan prepared from the published lesson. Review it before using it with students.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not prepare the teaching plan.");
    } finally {
      setPlanBusy(false);
    }
  }

  async function generateAvatarPreview() {
    if (selectedAvatarEngine !== "infinitetalk") {
      setError("The selected avatar engine is not connected yet. InfiniteTalk is the active renderer.");
      return;
    }
    if (!teachingPlan || !renderPortraitFile || !renderAudioFile) {
      setError("Prepare and review a teaching plan, then choose the teacher portrait and speech audio.");
      return;
    }
    if (!state?.profile?.consentActive) {
      setError("Active likeness consent is required before generating an avatar video.");
      return;
    }
    setRenderBusy(true); setError(""); setNotice("");
    try {
      const motion = teachingPlan.segments.slice(0, 8).map(segment =>
        segment.expression + " expression, " + segment.handGesture.replaceAll("_", " ") +
        " hand gesture, " + segment.bodyMovement.replaceAll("_", " ") +
        " body movement, " + segment.gazeTarget.replaceAll("_", " ") + " gaze"
      ).join("; ");
      const prompt = "A realistic professional teacher delivering an educational lesson to a student. Preserve the teacher identity from the reference portrait. Natural eye contact, expressive but subtle facial expressions, coordinated head and upper-body movement, purposeful explanatory hand gestures, relaxed hands between gestures, natural posture, no robotic repetition. Teaching choreography cues: " + motion;
      const form = new FormData();
      form.append("image", renderPortraitFile);
      form.append("audio", renderAudioFile);
      form.append("prompt", prompt.slice(0, 1750));
      form.append("resolution", "480p");
      const response = await fetch(AI_API + "/api/v1/avatar/infinitetalk/render", { method: "POST", body: form, cache: "no-store" });
      const submitted = await response.json().catch(() => null);
      if (!response.ok) throw new Error(submitted?.detail || "Avatar generation failed (" + response.status + ").");
      if (!submitted?.jobId) throw new Error("Avatar worker did not return a render job ID.");
      setNotice("Avatar job submitted to Colab. Rendering can take several minutes; keep the Colab session running.");
      let job: { status: string; error?: string; render_seconds?: number } | null = null;
      for (let attempt = 0; attempt < 1440; attempt++) {
        await new Promise(resolve => window.setTimeout(resolve, 5000));
        const statusResponse = await fetch(AI_API + "/api/v1/avatar/infinitetalk/jobs/" + encodeURIComponent(submitted.jobId), { cache: "no-store" });
        const statusData = await statusResponse.json().catch(() => null);
        if (!statusResponse.ok) throw new Error(statusData?.detail || "Could not check avatar render status.");
        job = statusData;
        if (job?.status === "completed" || job?.status === "failed") break;
      }
      if (!job || job.status !== "completed") throw new Error(job?.error || "Avatar render did not finish within the two-hour preview window.");
      const videoResponse = await fetch(AI_API + "/api/v1/avatar/infinitetalk/jobs/" + encodeURIComponent(submitted.jobId) + "/video", { cache: "no-store" });
      if (!videoResponse.ok) {
        const data = await videoResponse.json().catch(() => null);
        throw new Error(data?.detail || "Could not download the generated avatar video.");
      }
      const blob = await videoResponse.blob();
      if (!blob.size || !blob.type.includes("video")) throw new Error("Avatar worker returned an invalid video response.");
      if (renderVideoUrl) URL.revokeObjectURL(renderVideoUrl);
      setRenderVideoUrl(URL.createObjectURL(blob));
      setRenderSeconds(job.render_seconds ? String(job.render_seconds) : "");
      setNotice("InfiniteTalk generated a preview. Review identity, lip-sync, expressions and body movement before publishing.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not generate the avatar preview.");
    } finally {
      setRenderBusy(false);
    }
  }

  function chooseTeachingSegment(index: number) {
    setActiveTeachingSegment(index);
    setActiveBoardActionIndex(0);
  }

  async function copySelectedScript() {
    if (!selectedLesson) return;
    try {
      await navigator.clipboard.writeText(
        selectedLesson.title + "\n\n" + selectedLesson.description + "\n\n" + selectedLesson.content
      );
      setNotice("Lesson script copied. It is taken directly from the published course.");
    } catch {
      setError("Clipboard access was blocked by your browser.");
    }
  }

  if (loading) return <section className="ts-avatar-studio"><p>Loading your virtual teacher workspace…</p></section>;

  return <section className="ts-avatar-studio">
    <div className="ts-avatar-hero">
      <div className="ts-avatar-hero-copy">
        <span className="ts-avatar-eyebrow">VIRTUAL TEACHER STUDIO</span>
        <h3>Bring your teaching presence to life.</h3>
        <p>Create your teacher identity, add an approved photo or video, then prepare real lesson scripts from your published courses for avatar-led teaching videos.</p>
        <div className="ts-avatar-hero-meta"><span><i/> Private media storage</span><span>Photo + video source</span><span>Course-linked lessons</span></div>
      </div>
      <div className="ts-avatar-preview-card">
        <div className="ts-avatar-preview-screen">
          {previewUrl && mediaType === "video" ? <video src={previewUrl} controls playsInline/> :
            previewUrl && mediaType === "photo" ? <div className="ts-avatar-image-preview" style={{ backgroundImage: "url(" + previewUrl + ")" }}/> :
            <div className="ts-avatar-preview-placeholder"><span>VT</span><small>YOUR TEACHING AVATAR</small></div>}
        </div>
        <div className="ts-avatar-preview-caption"><span className="ts-avatar-live-dot"/><div><strong>{displayName || "Your teacher identity"}</strong><small>{language} · Teaching avatar</small></div></div>
      </div>
    </div>

    {error && <p className="ts-alert error" role="alert">{error}</p>}
    {notice && <p className="ts-alert success" role="status">{notice}</p>}

    <div className="ts-avatar-progress">
      <div className={state?.profile ? "complete" : "current"}><span>01</span><div><strong>Identity</strong><small>{state?.profile ? "Saved" : "Set up profile"}</small></div></div>
      <div className={consentActive ? "complete" : ""}><span>02</span><div><strong>Permission</strong><small>{consentActive ? "Confirmed" : "Required"}</small></div></div>
      <div className={(state?.media.length ?? 0) > 0 ? "complete" : ""}><span>03</span><div><strong>Source media</strong><small>{state?.media.length ? (state.media.length + " uploaded") : "Add photo or video"}</small></div></div>
      <div className={selectedCourseId && selectedLessonId ? "complete" : ""}><span>04</span><div><strong>Course lessons</strong><small>{selectedLessonId ? "1 lesson selected" : "Choose a published lesson"}</small></div></div>
    </div>

    <div className="ts-avatar-workspace">
      <div className="ts-avatar-main-column">
        <form className="ts-avatar-card ts-avatar-profile" onSubmit={saveProfile}>
          <div className="ts-avatar-card-heading"><div><span>01 / IDENTITY</span><h4>Your teacher profile</h4><p>This name and language identify the virtual teacher students will learn from.</p></div><b>PROFILE</b></div>
          <div className="ts-avatar-form-grid">
            <label>Avatar display name<input value={displayName} onChange={e => setDisplayName(e.target.value)} minLength={2} maxLength={120} required placeholder="e.g. Professor Kundan"/></label>
            <label>Teaching language<select value={language} onChange={e => setLanguage(e.target.value)}><option>English</option><option>Hindi</option><option>Hinglish</option><option>Other</option></select></label>
          </div>
          <button className="ts-primary" disabled={busy || displayName.trim().length < 2}>{busy ? "Saving…" : "Save teacher identity"}</button>
        </form>

        <section className="ts-avatar-card ts-avatar-source">
          <div className="ts-avatar-card-heading"><div><span>02 / CREATE YOUR LOOK</span><h4>Choose your source</h4><p>Start with a clear photo for a talking portrait, or upload a video for a more natural motion reference.</p></div><b>{photoCount + videoCount} / 10</b></div>
          <div className="ts-avatar-source-options">
            <button type="button" className={mediaType === "photo" ? "selected" : ""} onClick={() => { setMediaType("photo"); setFile(null); }}>
              <span className="ts-avatar-source-icon">▧</span><strong>Photo avatar</strong><small>One clear, front-facing image. Good lighting, visible face, no other people.</small><em>{photoCount} photos stored</em>
            </button>
            <button type="button" className={mediaType === "video" ? "selected" : ""} onClick={() => { setMediaType("video"); setFile(null); }}>
              <span className="ts-avatar-source-icon">▶</span><strong>Video avatar</strong><small>Use a short, steady recording with clear speech, natural expressions and even lighting.</small><em>{videoCount} videos stored</em>
            </button>
          </div>
          <div className="ts-avatar-capture-guide">
            <strong>{mediaType === "photo" ? "Photo checklist" : "Video checklist"}</strong>
            {mediaType === "photo" ?
              <ul><li>Face the camera with your full face visible.</li><li>Use a clean background and soft, even light.</li><li>Upload only a likeness you own or are authorised to use.</li></ul> :
              <ul><li>Record in a quiet, well-lit place with the camera at eye level.</li><li>Keep your face in frame and speak naturally without cuts.</li><li>Use your own recording; the provider may require a separate identity-consent recording.</li></ul>}
          </div>
          <form className="ts-avatar-upload-form" onSubmit={uploadMedia}>
            <label className="ts-avatar-dropzone" htmlFor="teacher-avatar-file">
              <span className="ts-avatar-upload-symbol">↑</span>
              <strong>{file ? file.name : "Choose " + mediaType + " from your device"}</strong>
              <small>{file ? formatSize(file.size) + " · Ready to upload" : "Browse your files · " + (mediaType === "photo" ? "JPG, PNG or WebP · max 15 MB" : "MP4 or WebM · max 100 MB")}</small>
              <input id="teacher-avatar-file" type="file" accept={mediaType === "photo" ? "image/jpeg,image/png,image/webp,.jpg,.jpeg,.png,.webp" : "video/mp4,video/webm,.mp4,.webm"} onChange={e => setFile(e.target.files?.[0] ?? null)}/>
            </label>
            {file && <div className="ts-avatar-file-preview">{mediaType === "video" ? <video src={previewUrl} controls playsInline/> : <div className="ts-avatar-image-preview" style={{ backgroundImage: "url(" + previewUrl + ")" }}/>}<div><strong>{file.name}</strong><small>{formatSize(file.size)} · Preview before upload</small></div><button type="button" className="ts-text-button" onClick={() => setFile(null)}>Remove</button></div>}
            <button className="ts-primary" disabled={busy || !file || !consentActive || (state?.media.length ?? 0) >= 10}>{busy ? "Uploading securely…" : "Upload " + mediaType}</button>
            {!consentActive && <small className="ts-avatar-inline-hint">Confirm likeness permission below before uploading.</small>}
          </form>
          <div className="ts-avatar-library-inline">
            <div className="ts-avatar-library-heading"><div><span>YOUR UPLOADS</span><strong>Source media library</strong></div><b>{state?.media.length ?? 0} / 10</b></div>
            {state?.media.length ? <div className="ts-avatar-media-list">{state.media.map(item => <article key={item.id}><div className="ts-avatar-media-kind">{item.mediaType === "video" ? "▶" : "▧"}</div><div className="ts-avatar-media-info"><strong>{item.originalFileName}</strong><span>{item.mediaType.toUpperCase()} · {formatSize(item.sizeBytes)} · {new Date(item.uploadedAtUtc).toLocaleString()}</span><small>Private storage · {item.status}</small></div><button className="ts-secondary" disabled={busy} onClick={() => void deleteMedia(item.id)}>Delete</button></article>)}</div> : <p className="ts-avatar-empty">Uploaded photos and videos will appear here.</p>}
          </div>
        </section>

        <section className="ts-avatar-card ts-avatar-course">
          <div className="ts-avatar-card-heading"><div><span>03 / TEACH FROM YOUR COURSE</span><h4>Turn published lessons into teaching scripts</h4><p>Select a published course. Its actual published lesson content will be loaded here for video preparation.</p></div><b>COURSE LINK</b></div>
          <label className="ts-avatar-course-select">Published course
            <select value={selectedCourseId} onChange={e => setSelectedCourseId(e.target.value)}>
              <option value="">Choose a published course…</option>
              {publishedCourses.map(course => <option key={course.id} value={course.id}>{course.title}</option>)}
            </select>
          </label>
          {!publishedCourses.length && <p className="ts-avatar-empty">No published courses are available yet. Publish a course in Course Builder to use its lessons here.</p>}
          {courseLoading && <p className="ts-avatar-inline-hint">Loading published chapters and lessons…</p>}
          {selectedCourse && !courseLoading && <>
            <div className="ts-avatar-course-summary"><div><small>SELECTED COURSE</small><strong>{selectedCourse.title}</strong><span>{courseChapters.length} chapters · {courseLessons.length} published lessons available</span></div><span className="ts-status published">PUBLISHED</span></div>
            {courseLessons.length ? <div className="ts-avatar-lesson-picker">
              {courseChapters.map(chapter => {
                const lessons = courseLessons.filter(lesson => lesson.chapterId === chapter.id);
                if (!lessons.length) return null;
                return <div className="ts-avatar-course-chapter" key={chapter.id}><strong>Chapter {chapter.sequence} · {chapter.title}</strong>
                  {lessons.map(lesson => <div className={selectedLessonId === lesson.id ? "ts-avatar-course-lesson-row selected" : "ts-avatar-course-lesson-row"} key={lesson.id}>
                    <label><input type="radio" name="avatar-course-lesson" checked={selectedLessonId === lesson.id} onChange={() => chooseLesson(lesson.id)}/>
                      <span><b>{lesson.title}</b><small>{lesson.description || "Published lesson"} · {lesson.durationMinutes ?? 10} min</small></span>
                    </label>
                    <button type="button" onClick={() => chooseLesson(lesson.id)}>Preview</button>
                  </div>)}
                </div>;
              })}
            </div> : <div className="ts-avatar-empty ts-avatar-no-lessons"><strong>This course is published, but none of its lessons are published yet.</strong><p>To prepare a teaching plan, first unpublish this course, publish the lessons you want students to access in Course Builder, and then publish the course again. The published lesson content will appear here automatically.</p><button type="button" className="ts-secondary" onClick={() => onOpenCourseBuilder(selectedCourse.id)}>Open this course in Course Builder</button></div>}
            {selectedLesson && <article className="ts-avatar-script-preview"><div><span>LESSON SCRIPT PREVIEW</span><button type="button" className="ts-text-button" onClick={() => void copySelectedScript()}>Copy script</button></div><h5>{selectedLesson.title}</h5><p>{selectedLesson.description}</p><pre>{selectedLesson.content || "No lesson content is available."}</pre></article>}
            <section className="ts-avatar-teaching-planner">
              <div className="ts-avatar-card-heading"><div><span>04 / INTELLIGENT TEACHING PREPARATION</span><h4>Prepare how the teacher will teach</h4><p>The AI studies the selected published lesson and creates a focused teaching plan. It does not simply read the book aloud.</p></div><b>TEACHING BRAIN</b></div>
              <div className="ts-avatar-model-row">
                <label>Installed Ollama model
                  <select value={selectedModel} onChange={event => {
                    const value = event.target.value;
                    setSelectedModel(value);
                    try { window.localStorage.setItem("vt-ollama-model", value); } catch { /* Manual choice remains in state. */ }
                  }}>
                    <option value="">{modelLoading ? "Loading installed models…" : "Choose a model manually…"}</option>
                    {availableModels.map(model => <option key={model} value={model}>{model}</option>)}
                  </select>
                </label>
                <button type="button" className="ts-primary" disabled={planBusy || modelLoading || !selectedModel || !selectedLesson} onClick={() => void prepareTeachingPlan()}>
                  {planBusy ? "Understanding lesson…" : "Prepare teaching plan"}
                </button>
              </div>
              {modelError && <p className="ts-avatar-inline-hint">{modelError} Check that the AI API and Ollama are running.</p>}
              <section className="ts-avatar-engine-picker">
                <div className="ts-avatar-engine-heading"><div><span>AVATAR GENERATION ENGINE</span><strong>Choose what animates the teacher</strong><small>Try every candidate separately. Your choice is saved in this browser; it does not change the teaching AI model.</small></div><b>ENGINE LAB</b></div>
                <div className="ts-avatar-engine-list">
                  {AVATAR_ENGINES.map(engine => <label key={engine.id} className={selectedAvatarEngine === engine.id ? "ts-avatar-engine-option selected" : "ts-avatar-engine-option"}>
                    <input type="radio" name="avatar-engine" value={engine.id} checked={selectedAvatarEngine === engine.id} disabled={!engine.available} onChange={() => {
                      setSelectedAvatarEngine(engine.id);
                      try { window.localStorage.setItem("vt-avatar-engine", engine.id); } catch { /* Keep the selection for this session. */ }
                    }}/>
                    <span className="ts-avatar-engine-option-main"><strong>{engine.name}</strong><small>{engine.description}</small><span className="ts-avatar-engine-tags">{engine.capabilities.map(capability => <em key={capability}>{capability}</em>)}</span><small><b>Input:</b> {engine.sourceModes} · <b>Hardware:</b> {engine.hardware}</small><small><b>Language:</b> {engine.languageNote}</small><small><b>Licence:</b> {engine.licenseNote}</small></span>
                    <span className={"ts-avatar-engine-kind " + engine.tier}>{engine.available ? "Connected" : "Planned"}</span>
                  </label>)}
                </div>
                <p className="ts-avatar-engine-warning">InfiniteTalk worker status: <strong>{infinitetalkWorkerStatus}</strong>. Start the InfiniteTalk Colab notebook and configure its URL/token in services/ai-api/.env. LongCat and the other engines remain planned.</p>
              </section>
              <label className="ts-avatar-teaching-prompt">Teacher instructions · editable
                <textarea value={teacherInstructions} onChange={event => setTeacherInstructions(event.target.value)} rows={6}/>
                <small>These instructions are saved in this browser and sent with each teaching-plan request. The published lesson remains the factual source.</small>
              </label>
              {teachingPlan && <>
                <div className="ts-avatar-plan-summary">
                  <span>AI TEACHING PLAN · {teachingPlan.model}</span>
                  <strong>{teachingPlan.teachingGoal}</strong>
                  <small>{teachingPlan.segments.length} teaching moments · Teacher review required</small>
                </div>
                {teachingPlan.omittedMaterial.length > 0 && <details className="ts-avatar-omissions"><summary>Material not spoken aloud ({teachingPlan.omittedMaterial.length})</summary><ul>{teachingPlan.omittedMaterial.map((item, index) => <li key={index}>{item}</li>)}</ul></details>}
                <div className="ts-avatar-teaching-layout">
                  <div className="ts-avatar-segment-list">
                    {teachingPlan.segments.map((segment, index) => <button type="button" key={segment.sequence} className={index === activeTeachingSegment ? "active" : ""} onClick={() => chooseTeachingSegment(index)}>
                      <span>{String(index + 1).padStart(2, "0")}</span><div><strong>{segment.purpose}</strong><small>{segment.expression} · {segment.handGesture} · {segment.bodyMovement}</small></div>
                    </button>)}
                  </div>
                  <div className="ts-avatar-teaching-detail">
                    {currentTeachingSegment && <>
                      <div className="ts-avatar-expression-row"><span>Expression: <b>{currentTeachingSegment.expression}</b></span><span>Gaze: <b>{currentTeachingSegment.gazeTarget}</b></span><span>Head: <b>{currentTeachingSegment.headMovement}</b></span><span>Hand: <b>{currentTeachingSegment.handGesture}</b></span><span>Body: <b>{currentTeachingSegment.bodyMovement}</b></span><span>Intensity: <b>{currentTeachingSegment.gestureIntensity}</b></span><span>Board: <b>{currentTeachingSegment.boardInteraction}</b></span></div>
                      <h5>{currentTeachingSegment.purpose}</h5>
                      <p>{currentTeachingSegment.spokenText}</p>
                      {currentTeachingSegment.checkUnderstanding && <div className="ts-avatar-checkpoint">Pause here and check whether the student understands before continuing.</div>}
                      <div className="ts-avatar-segment-navigation">
                        <button type="button" disabled={activeTeachingSegment === 0} onClick={() => chooseTeachingSegment(activeTeachingSegment - 1)}>Previous moment</button>
                        <span>{activeTeachingSegment + 1} / {teachingPlan.segments.length}</span>
                        <button type="button" disabled={activeTeachingSegment >= teachingPlan.segments.length - 1} onClick={() => chooseTeachingSegment(activeTeachingSegment + 1)}>Next moment</button>
                      </div>
                    </>}
                  </div>
                </div>
                <div className="ts-avatar-smartboard">
                  <div className="ts-avatar-smartboard-heading"><div><span>VIRTUAL CLASSROOM</span><strong>Smart board</strong></div><small>{currentTeachingSegment?.boardActions.length ?? 0} board actions in this teaching moment</small></div>
                  {currentTeachingSegment?.boardActions.length ? <>
                    <div className="ts-avatar-board-tabs">{currentTeachingSegment.boardActions.map((action, index) => <button type="button" key={index} className={index === activeBoardActionIndex ? "active" : ""} onClick={() => setActiveBoardActionIndex(index)}>{action.title || action.action.replaceAll("_", " ")}</button>)}</div>
                    <div className="ts-avatar-board-canvas">
                      {currentBoardAction?.action === "draw_diagram" ? <div className="ts-avatar-board-diagram">
                        {boardDiagramNodes.length > 1 ? boardDiagramNodes.map((node, index) => <div className="ts-avatar-board-diagram-step" key={index}><span>{node}</span>{index < boardDiagramNodes.length - 1 && <b>→</b>}</div>) : <pre>{currentBoardAction.content}</pre>}
                      </div> : currentBoardAction?.action === "show_code" ? <pre className="code">{currentBoardAction.content}</pre> :
                      currentBoardAction?.action === "show_formula" ? <div className="formula">{currentBoardAction.content}</div> :
                      currentBoardAction?.action === "show_image" ? <div className="visual-brief"><b>Visual to create</b><p>{currentBoardAction.visualBrief || currentBoardAction.content}</p><small>No image is claimed to have been generated yet.</small></div> :
                      currentBoardAction?.action === "clear_board" ? <div className="empty">The board is cleared for the next explanation.</div> :
                      <div className={currentBoardAction?.action === "highlight" ? "highlight" : "board-text"}>{currentBoardAction?.content}</div>}
                    </div>
                    {currentBoardAction?.visualBrief && currentBoardAction.action !== "show_image" && <p className="ts-avatar-board-brief">Teaching visual guidance: {currentBoardAction.visualBrief}</p>}
                  </> : <div className="ts-avatar-board-empty">No board action is needed for this teaching moment. The teacher can explain it verbally.</div>}
                </div>
                <div className="ts-avatar-plan-closing"><b>Understanding check</b><p>{teachingPlan.closingQuestion}</p></div>
              </>}
            </section>
            <div className="ts-avatar-video-action"><div><strong>Generate an avatar preview</strong><small>InfiniteTalk is connected through its own Colab worker. This preview requires a teacher portrait and speech audio; TTS is not connected yet.</small></div></div>
            <div className="ts-avatar-render-controls">
              <label>Teacher portrait for this render<input type="file" accept="image/png,image/jpeg,image/webp" onChange={event => setRenderPortraitFile(event.target.files?.[0] ?? null)}/><small>{renderPortraitFile?.name || "Choose a clear, front-facing portrait (max 20 MB)."}</small></label>
              <label>Generated teacher speech audio<input type="file" accept="audio/wav,audio/mpeg,audio/flac,audio/mp4,audio/x-m4a" onChange={event => setRenderAudioFile(event.target.files?.[0] ?? null)}/><small>{renderAudioFile?.name || "Choose WAV, MP3, FLAC or M4A audio (max 100 MB)."}</small></label>
              <button type="button" className="ts-primary" disabled={renderBusy || infinitetalkWorkerStatus !== "ready" || !teachingPlan || !renderPortraitFile || !renderAudioFile || !state?.profile?.consentActive || selectedAvatarEngine !== "infinitetalk"} onClick={() => void generateAvatarPreview()}>{renderBusy ? "Generating avatar video in Colab…" : "Generate InfiniteTalk preview"}</button>
              {selectedAvatarEngine !== "infinitetalk" && <small>InfiniteTalk is the only connected renderer. LongCat and the other engines are shown as future options and cannot be selected yet.</small>}
              {renderVideoUrl && <div className="ts-avatar-render-result"><video controls playsInline src={renderVideoUrl}/><small>{renderSeconds ? "Render time: " + renderSeconds + " seconds" : "Preview generated"} · Not published to students.</small></div>}
            </div>
          </>}
        </section>

      </div>

      <aside className="ts-avatar-side-column">
        <section className="ts-avatar-card ts-avatar-consent">
          <div className="ts-avatar-card-heading"><div><span>PERMISSION & SAFETY</span><h4>Likeness permission</h4></div><span className={consentActive ? "ts-status published" : "ts-status"}>{consentActive ? "ACTIVE" : "REQUIRED"}</span></div>
          <p>{CONSENT_COPY}</p>
          {consentActive ? <button className="ts-secondary" disabled={busy} onClick={() => void revokeConsent()}>Revoke consent</button> : <>
            <label className="ts-consent-check"><input type="checkbox" checked={consentChecked} onChange={e => setConsentChecked(e.target.checked)}/><span>I have read and agree to the likeness-use consent above.</span></label>
            <button className="ts-primary" disabled={busy || !consentChecked || !state?.profile} onClick={() => void grantConsent()}>{busy ? "Recording…" : "Confirm permission"}</button>
            {!state?.profile && <small>Save your teacher identity first.</small>}
          </>}
        </section>

        <section className="ts-avatar-card ts-avatar-status">
          <div className="ts-avatar-card-heading"><div><span>PROCESSING</span><h4>Avatar status</h4></div></div>
          <div className="ts-avatar-status-row"><span>Teacher profile</span><b>{state?.profile ? "Saved" : "Not set up"}</b></div>
          <div className="ts-avatar-status-row"><span>Likeness permission</span><b>{consentActive ? "Active" : "Not active"}</b></div>
          <div className="ts-avatar-status-row"><span>Source media</span><b>{state?.media.length ? "Uploaded" : "Waiting"}</b></div>
          <div className="ts-avatar-status-row"><span>Avatar engine</span><b className="not-ready">{selectedAvatarEngine ? AVATAR_ENGINES.find(engine => engine.id === selectedAvatarEngine)?.name + " selected" : "Choose an engine"}</b></div>
          {state?.jobs.length ? <div className="ts-avatar-job-list">{state.jobs.map(job => <article key={job.id}><strong>{job.jobType}</strong><span>{job.status} · {job.provider}</span><p>{job.message}</p></article>)}</div> : <p className="ts-avatar-provider-note">Your uploads and permissions are saved. No avatar model is being trained and no video is being rendered yet because a generation provider is not connected.</p>}
        </section>

        <section className="ts-avatar-card ts-avatar-next">
          <span>WHAT HAPPENS NEXT</span>
          <ol><li><b>Build your avatar</b><small>Connect a photo/video avatar provider and complete its required identity checks.</small></li><li><b>Prepare course scenes</b><small>Use selected published lesson content as the presenter script.</small></li><li><b>Review and publish</b><small>Preview each generated lesson video before attaching it to the student course.</small></li></ol>
        </section>
      </aside>
    </div>
  </section>;
}
