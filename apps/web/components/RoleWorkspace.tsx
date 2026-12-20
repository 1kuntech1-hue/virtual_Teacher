"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import type { FormEvent } from "react";

type Tenant={id:string;name:string;role:string};
type Course={id:string;title:string;description:string;status:string};
type Batch={id:string;name:string;description:string;status:string;startsOn?:string;endsOn?:string};
type Chapter={id:string;title:string;description:string;sequence:number};
type Lesson={id:string;title:string;content:string;sequence:number;durationMinutes:number;isPublished:boolean};
type Member={userId:string;email:string;displayName:string;role:string};
type Material={id:string;fileName:string;contentType:string;sizeBytes:number};
const API=(process.env.NEXT_PUBLIC_PLATFORM_API_URL??"http://localhost:8080").replace(/\/$/,"");
async function csrf(){const r=await fetch(API+"/api/v1/auth/csrf",{credentials:"include",cache:"no-store"});const d=await r.json();if(!r.ok)throw new Error(d.error??"Could not obtain security token.");return d.requestToken as string;}
async function request<T>(path:string,tenant:string,method="GET",body?:unknown):Promise<T>{const headers=new Headers();headers.set("X-Tenant-Id",tenant);if(body!==undefined)headers.set("Content-Type","application/json");if(method!=="GET"&&method!=="HEAD")headers.set("X-CSRF-TOKEN",await csrf());const r=await fetch(API+path,{method,headers,body:body===undefined?undefined:JSON.stringify(body),credentials:"include",cache:"no-store"});const d=r.status===204?null:await r.json().catch(()=>null);if(!r.ok){const validation=d?.errors?Object.values(d.errors).flat().join(" "):"";throw new Error(d?.error??d?.detail??validation??d?.title??`Request failed (${r.status})`);}return d as T;}
const routes={Owner:"owner",Admin:"admin",Teacher:"teacher",Student:"student"} as const;
type Role=keyof typeof routes;
export default function RoleWorkspace({role}:{role:Role}){
 const [email,setEmail]=useState("");const [password,setPassword]=useState("");const [logged,setLogged]=useState(false);const [authMode,setAuthMode]=useState<"signin"|"signup">("signin");const [displayName,setDisplayName]=useState("");const [tenantName,setTenantName]=useState("");const [tenantSlug,setTenantSlug]=useState("");const [rememberMe,setRememberMe]=useState(true);const [showPassword,setShowPassword]=useState(false);const [confirmPassword,setConfirmPassword]=useState("");const [tenants,setTenants]=useState<Tenant[]>([]);const [tenant,setTenant]=useState("");const [actualRole,setActualRole]=useState("");const [courses,setCourses]=useState<Course[]>([]);const [batches,setBatches]=useState<Batch[]>([]);const [members,setMembers]=useState<Member[]>([]);const [courseId,setCourseId]=useState("");const [chapters,setChapters]=useState<Chapter[]>([]);const [chapterId,setChapterId]=useState("");const [lessons,setLessons]=useState<Lesson[]>([]);const [materials,setMaterials]=useState<Material[]>([]);const [notice,setNotice]=useState("");const [error,setError]=useState("");const [busy,setBusy]=useState(false);
 const [courseTitle,setCourseTitle]=useState("");const [courseDescription,setCourseDescription]=useState("");const [batchName,setBatchName]=useState("");const [memberEmail,setMemberEmail]=useState("");const [memberName,setMemberName]=useState("");const [memberPassword,setMemberPassword]=useState("");const [showMemberPassword,setShowMemberPassword]=useState(false);const [memberRole,setMemberRole]=useState("Student");const [chapterTitle,setChapterTitle]=useState("");const [lessonTitle,setLessonTitle]=useState("");const [lessonContent,setLessonContent]=useState("");const [materialTitle,setMaterialTitle]=useState("");const [materialKey,setMaterialKey]=useState("");const [targetUserId,setTargetUserId]=useState("");const [targetRole,setTargetRole]=useState("Teacher");const [batchTargetId,setBatchTargetId]=useState("");const [batchTargetRole,setBatchTargetRole]=useState("Student");const [activeBatchId,setActiveBatchId]=useState("");
 const base=`/api/v1/tenant/${routes[role]}`;const contentBase=courseId?`${base}/courses/${courseId}/content`:"";
 const canManage=role==="Owner"||role==="Admin";
 const selectedCourse=useMemo(()=>courses.find(c=>c.id===courseId),[courses,courseId]);
 // Reuse the session created by the unified sign-in page. Role pages must not ask
 // an already authenticated user to sign in a second time.
 useEffect(()=>{let cancelled=false;(async()=>{try{
  const meResponse=await fetch(API+"/api/v1/me",{credentials:"include",cache:"no-store"});
  if(!meResponse.ok)return;
  const me=await meResponse.json() as {role?:string};
  if(cancelled)return;
  if(me.role&&me.role!==role){setError(`This account belongs in the ${me.role} workspace.`);return;}
  const tenantResponse=await fetch(API+"/api/v1/tenants",{credentials:"include",cache:"no-store"});
  const tenantData=await tenantResponse.json().catch(()=>[]);
  if(!tenantResponse.ok)throw new Error("Could not load your institution workspace.");
  if(cancelled)return;
  const available=tenantData as Tenant[];
  setTenants(available);setLogged(true);
  const selected=available.find(item=>item.role===role)??available[0];
  if(selected)await loadTenant(selected.id);
  else setError("Your account is signed in, but it has no institution membership for this workspace.");
 }catch(e){if(!cancelled)setError(e instanceof Error?e.message:"Could not restore your sign-in session.");}})();return()=>{cancelled=true;};},[role]);
 async function loadTenant(id:string){setTenant(id);setError("");const context=await request<{role:string}>("/api/v1/tenant/context",id);setActualRole(context.role);if(context.role!==role){setError(`This account has the ${context.role} role, not the ${role} role. Open the matching workspace.`);setCourses([]);return;}const c=await request<Course[]>(base+"/courses",id);setCourses(c);setCourseId(c[0]?.id??"");if(canManage){const [b,m]=await Promise.all([request<Batch[]>(base+"/batches",id),request<Member[]>("/api/v1/tenant/members",id)]);setBatches(b);setActiveBatchId(b[0]?.id??"");setMembers(m);} }
 async function signIn(e:FormEvent){e.preventDefault();setBusy(true);setError("");try{await request("/api/v1/auth/login","", "POST",{email,password,rememberMe});const ts=await fetch(API+"/api/v1/tenants",{credentials:"include",cache:"no-store"}).then(async r=>{const d=await r.json();if(!r.ok)throw new Error(d.error??"Could not load institutions.");return d as Tenant[]});setTenants(ts);setLogged(true);const t=ts.find(x=>x.role===role)??ts[0];if(t)await loadTenant(t.id);else setError("No institution membership was found for this account.");}catch(e){setError(e instanceof Error?e.message:"Sign-in failed.");}finally{setBusy(false);}}

 async function signUp(e:FormEvent){
  e.preventDefault();
  if(password!==confirmPassword){setError("Passwords do not match.");return;}
  setBusy(true);setError("");setNotice("");
  let accountCreated=false;
  try{
   const slug=tenantSlug.trim().toLowerCase();
   await request("/api/v1/auth/register","", "POST",{email:email.trim(),password,displayName:displayName.trim(),tenantName:tenantName.trim(),tenantSlug:slug});
   accountCreated=true;
   const response=await fetch(API+"/api/v1/tenants",{credentials:"include",cache:"no-store"});
   const data=await response.json().catch(()=>null);
   if(!response.ok){
    setAuthMode("signin");
    setNotice("Your account was created successfully. Please sign in with the email and password you just registered.");
    return;
   }
   const ts=data as Tenant[];
   setTenants(ts);setLogged(true);
   const t=ts.find(x=>x.role==="Owner")??ts[0];
   if(t) await loadTenant(t.id);
   setNotice("Your institution Owner account was created successfully.");
   if(!t){setLogged(false);setAuthMode("signin");setNotice("Your account was created. Sign in to continue to your institution.");}
  }catch(e){
   if(accountCreated){setAuthMode("signin");setNotice("Your account was created. Automatic sign-in could not finish; please sign in with your new credentials.");}
   else setError(e instanceof Error?e.message:"Account creation failed.");
  }finally{setBusy(false);}
 }
 useEffect(()=>{if(logged&&tenant&&courseId){const load=async()=>{try{const p=`${base}/courses/${courseId}/content`;const [ch,ma]=await Promise.all([request<Chapter[]>(p+"/chapters",tenant),request<Material[]>(p+"/materials",tenant)]);setChapters(ch);setMaterials(ma);const first=ch[0]?.id??"";setChapterId(first);if(first)setLessons(await request<Lesson[]>(p+`/chapters/${first}/lessons`,tenant));else setLessons([]);}catch(e){setError(e instanceof Error?e.message:"Could not load course content.");}finally{/* asynchronous content loading does not own the global action spinner */}};void load();}},[logged,tenant,courseId,base]);
 async function run(action:()=>Promise<unknown>,success:string){setBusy(true);setError("");setNotice("");try{await action();setNotice(success);if(tenant)await loadTenant(tenant); }catch(e){setError(e instanceof Error?e.message:"Action failed.");}finally{setBusy(false);}}
 async function createCourse(e:FormEvent){e.preventDefault();await run(()=>request(base+"/courses",tenant,"POST",{title:courseTitle,description:courseDescription}),"Course created as Draft.");setCourseTitle("");setCourseDescription("");}
 async function createBatch(e:FormEvent){e.preventDefault();await run(()=>request(base+"/batches",tenant,"POST",{name:batchName,description:"",startsOn:null,endsOn:null}),"Batch created.");setBatchName("");}
 async function addMember(e:FormEvent){e.preventDefault();await run(()=>request("/api/v1/tenant/members",tenant,"POST",{email:memberEmail,role:memberRole}),"Institution member added.");setMemberEmail("");}
 async function createMemberAccount(e:FormEvent){e.preventDefault();await run(()=>request("/api/v1/tenant/members/accounts",tenant,"POST",{email:memberEmail,displayName:memberName,password:memberPassword,role:memberRole}),"New account created and added to the institution.");setMemberEmail("");setMemberName("");setMemberPassword("");}
 async function createChapter(e:FormEvent){e.preventDefault();await run(()=>request(contentBase+"/chapters",tenant,"POST",{title:chapterTitle,description:"",sequence:chapters.length+1}),"Chapter created.");setChapterTitle("");}
 async function createLesson(e:FormEvent){e.preventDefault();if(!chapterId)return;await run(()=>request(contentBase+`/chapters/${chapterId}/lessons`,tenant,"POST",{title:lessonTitle,description:"",content:lessonContent,contentType:"text/markdown",sequence:lessons.length+1,durationMinutes:10}),"Lesson created as unpublished.");setLessonTitle("");setLessonContent("");}
 async function chooseChapter(id:string){setChapterId(id);if(!id)return;try{setLessons(await request<Lesson[]>(contentBase+`/chapters/${id}/lessons`,tenant));}catch(e){setError(e instanceof Error?e.message:"Could not load lessons.");}}
 async function publishCourse(c:Course){await run(()=>request(base+`/courses/${c.id}/publish`,tenant,"POST"),"Course published.");}
 async function publishLesson(l:Lesson){if(!chapterId)return;await run(()=>request(contentBase+`/chapters/${chapterId}/lessons/${l.id}/publication`,tenant,"PUT",{isPublished:!l.isPublished}),l.isPublished?"Lesson unpublished.":"Lesson published.");}
 async function assignCourseMember(){if(!courseId||!targetUserId)return;const path=targetRole==="Teacher"?base+`/courses/${courseId}/teachers`:base+`/courses/${courseId}/students`;const body=targetRole==="Teacher"?{teacherUserId:targetUserId}:{studentUserId:targetUserId,batchId:null};await run(()=>request(path,tenant,"POST",body),`${targetRole} assigned to course.`);}
 async function addBatchMember(){if(!batchTargetId||!activeBatchId)return;await run(()=>request(base+`/batches/${activeBatchId}/members`,tenant,"POST",{userId:batchTargetId,role:batchTargetRole}),`${batchTargetRole} added to batch.`);}
 async function registerMaterial(e:FormEvent){e.preventDefault();await run(()=>request(contentBase+"/materials",tenant,"POST",{fileName:materialTitle,contentType:"application/octet-stream",sizeBytes:1,storageKey:materialKey,chapterId:null,lessonId:null}),"Material metadata registered. Actual file upload is not enabled yet.");setMaterialTitle("");setMaterialKey("");}
 async function signOut(){try{await request("/api/v1/auth/logout","","POST",{});}finally{setLogged(false);setTenants([]);setCourses([]);setTenant("");setActualRole("");}}
 const title={Owner:"Institution Owner",Admin:"Institution Admin",Teacher:"Teacher",Student:"Student"}[role];
 return <main className="role-shell"><header className="role-header"><Link href="/" className="institution-brand">VT</Link><div><p className="eyebrow">VIRTUAL TEACHER · ROLE WORKSPACE</p><h1>{title}</h1></div><nav><Link href="/owner">Owner</Link><Link href="/admin">Admin</Link><Link href="/teacher">Teacher</Link><Link href="/student">Student</Link><Link href="/institution">Members</Link></nav></header>
 {!logged?<section className="auth-experience">
 <header className="auth-site-header"><Link href="/" className="auth-site-brand"><span className="auth-brand-mark">VT</span><span><strong>Virtual Teacher</strong><small>Learn · Practice · Grow</small></span></Link><nav aria-label="Main navigation"><Link href="/courses">Courses</Link><Link href="/features">Features</Link><Link href="/support">Support</Link><Link href="/about">About</Link></nav></header>
 <aside className="auth-visual">
  <div className="auth-visual-top"><span className="auth-brand-mark">VT</span><span className="auth-brand-name">VIRTUAL TEACHER</span><span className="auth-live"><i/> LEARNING, REIMAGINED</span></div>
  <div className="teacher-stage" aria-hidden="true">
   <div className="teacher-glow"/>
   <img className="teacher-portrait" src="/images/virtual-teacher-left-panel.png" alt="Teacher welcoming learners in a classroom" />
   <div className="teacher-caption"><span className="teacher-caption-kicker">MEET YOUR LEARNING COMPANION</span><strong>A teacher who makes<br/>every lesson feel human.</strong><span>Personal guidance. Clear explanations. Learning at your pace.</span></div>
  </div>
  <div className="auth-visual-footer"><span>Human-led learning, AI-powered support</span><span>01 / 04</span></div>
 </aside>
 <section className="auth-form-side">
  <div className="auth-form-wrap">
   <div className="auth-mobile-brand"><span className="auth-brand-mark">VT</span><span>VIRTUAL TEACHER</span></div>
   <p className="eyebrow">{authMode==="signin"?"WELCOME BACK":"START YOUR INSTITUTION"}</p>
   <h2>{authMode==="signin"?"Welcome to Virtual Teacher":"Create your learning space."}</h2>
   <p className="auth-subtitle">{authMode==="signin"?"Your learning journey starts here":"Set up your institution owner account. You can invite your team after setup."}</p>
   <div className="auth-tabs" role="tablist" aria-label="Authentication">
    <button type="button" role="tab" aria-selected={authMode==="signin"} className={authMode==="signin"?"selected":""} onClick={()=>{setAuthMode("signin");setError("");}}>Sign in</button>
    <button type="button" role="tab" aria-selected={authMode==="signup"} className={authMode==="signup"?"selected":""} onClick={()=>{setAuthMode("signup");setError("");}}>Create account</button>
   </div>
   <div className="workspace-picker"><span>Choose your role (workspace)</span><div>{(["Student","Teacher","Admin","Owner"] as Role[]).map(r=><Link key={r} href={"/"+routes[r]} className={role===r?"current":""} aria-current={role===r?"page":undefined}>{r==="Student"?"♧":r==="Teacher"?"✦":r==="Admin"?"▣":"◇"} <span>{r}</span></Link>)}</div></div>
   {authMode==="signin"?<form className="auth-fields" onSubmit={signIn}>
    <label>Email address<input type="email" value={email} onChange={e=>setEmail(e.target.value)} placeholder="you@institution.com" required autoComplete="username"/></label>
    <label>Password<div className="password-control"><input type={showPassword?"text":"password"} value={password} onChange={e=>setPassword(e.target.value)} placeholder="Enter your password" required autoComplete="current-password"/><button type="button" aria-label={showPassword?"Hide password":"Show password"} aria-pressed={showPassword} onClick={()=>setShowPassword(v=>!v)}>{showPassword?"Hide":"Show"}</button></div></label>
    <div className="auth-options"><label className="remember-option"><input type="checkbox" checked={rememberMe} onChange={e=>setRememberMe(e.target.checked)}/> Remember me</label><Link href="/forgot-password" className="auth-muted-link">Forgot password?</Link></div>
    <button type="submit" className="auth-primary" disabled={busy} aria-busy={busy}>{busy?"Signing in…":"Sign in to workspace"} <span>→</span></button>
    <div className="auth-or-divider"><span/>OR<span/></div>
    <button type="button" className="auth-google-button" onClick={()=>{setNotice("Google sign-in is not connected yet. Use your email and password for now.");setError("");}}> <strong aria-hidden="true">G</strong> Continue with Google</button>
   </form>:<form className="auth-fields" onSubmit={signUp}>
    <label>Your full name<input value={displayName} onChange={e=>setDisplayName(e.target.value)} placeholder="e.g. Aditi Sharma" required minLength={2} maxLength={120} autoComplete="name"/></label>
    <label>Work email<input type="email" value={email} onChange={e=>setEmail(e.target.value)} placeholder="you@institution.com" required maxLength={256} autoComplete="email"/></label>
    <label>Password<div className="password-control"><input type={showPassword?"text":"password"} value={password} onChange={e=>setPassword(e.target.value)} placeholder="10+ characters, mixed case, number & symbol" required minLength={10} maxLength={128} autoComplete="new-password"/><button type="button" aria-label={showPassword?"Hide password":"Show password"} aria-pressed={showPassword} onClick={()=>setShowPassword(v=>!v)}>{showPassword?"Hide":"Show"}</button></div></label>
    <label>Confirm password<div className="password-control"><input type={showPassword?"text":"password"} value={confirmPassword} onChange={e=>setConfirmPassword(e.target.value)} placeholder="Re-enter your password" required minLength={10} maxLength={128} autoComplete="new-password"/><button type="button" aria-label={showPassword?"Hide password":"Show password"} aria-pressed={showPassword} onClick={()=>setShowPassword(v=>!v)}>{showPassword?"Hide":"Show"}</button></div></label>
    <div className="auth-field-row"><label>Institution name<input value={tenantName} onChange={e=>{setTenantName(e.target.value);if(!tenantSlug||tenantSlug===tenantName.toLowerCase().replace(/[^a-z0-9]+/g,"-").replace(/^-|-$/g,""))setTenantSlug(e.target.value.toLowerCase().replace(/[^a-z0-9]+/g,"-").replace(/^-|-$/g,""));}} placeholder="Bright Future Academy" required minLength={2} maxLength={120}/></label><label>Institution URL<input value={tenantSlug} onChange={e=>setTenantSlug(e.target.value.toLowerCase().replace(/[^a-z0-9-]/g,""))} placeholder="bright-future" required pattern="[a-z0-9](?:[a-z0-9-]{1,58}[a-z0-9])"/></label></div>
    <p className="auth-signup-note">This creates an <strong>Institution Owner</strong> account. Student, Teacher and Admin accounts join through institution membership; users cannot select privileged roles during sign-up.</p>
    <button type="submit" className="auth-primary" disabled={busy} aria-busy={busy}>{busy?"Creating account…":"Create institution account"} <span>→</span></button>
   </form>}
   {error&&<p className="auth-feedback error" role="alert">{error}</p>}
   {notice&&<p className="auth-feedback success" role="status">{notice}</p>}
   <p className="auth-terms">By continuing, you agree to use Virtual Teacher responsibly and protect your institution&apos;s learning data.</p>
  </div>
 </section>
</section>:<><section className="role-welcome"><div><p className="eyebrow">WORKSPACE OVERVIEW</p><h2>Welcome to your {role.toLowerCase()} workspace</h2><p className="panel-muted">Manage and access learning operations using your institution permissions.</p></div><button className="secondary-button" onClick={()=>void signOut()}>Sign out</button></section><section className="panel role-toolbar"><label>Active institution<select value={tenant} onChange={e=>{setBusy(true);void loadTenant(e.target.value).catch(x=>setError(x instanceof Error?x.message:"Could not switch institution.")).finally(()=>setBusy(false));}}>{tenants.map(t=><option key={t.id} value={t.id}>{t.name} · {t.role}</option>)}</select></label><span className="role-chip">{actualRole||role}</span><span className="panel-muted">{courses.length} courses</span></section>
 <section className="role-grid"><article className="panel"><p className="eyebrow">COURSE CATALOG</p><h3>{role==="Student"?"My enrolled courses":role==="Teacher"?"My assigned courses":"Institution courses"}</h3>{courses.length?<div className="role-list">{courses.map(c=><button key={c.id} className={courseId===c.id?"role-list-item active":"role-list-item"} onClick={()=>setCourseId(c.id)}><strong>{c.title}</strong><span>{c.status}</span></button>)}</div>:<p className="panel-muted">No courses are currently available for this account.</p>}{canManage&&<form className="member-form" onSubmit={createCourse}><label>New course title<input value={courseTitle} onChange={e=>setCourseTitle(e.target.value)} required maxLength={160}/></label><label>Description<input value={courseDescription} onChange={e=>setCourseDescription(e.target.value)}/></label><button disabled={busy}>Create draft course</button></form>}</article>
 <article className="panel"><p className="eyebrow">COURSE CONTENT</p><h3>{selectedCourse?.title??"Select a course"}</h3>{selectedCourse&&<><p className="panel-muted">{selectedCourse.description||"No description"} · {selectedCourse.status}</p>{canManage&&selectedCourse.status==="Draft"&&<button disabled={busy} onClick={()=>void publishCourse(selectedCourse)}>Publish course</button>}{canManage&&<div className="role-assignment"><label className="role-field">Assign teacher or enroll student<select value={targetUserId} onChange={e=>setTargetUserId(e.target.value)}><option value="">Select institution member</option>{members.filter(m=>m.role===targetRole).map(m=><option key={m.userId} value={m.userId}>{m.displayName||m.email} · {m.email}</option>)}</select></label><label className="role-field">Action<select value={targetRole} onChange={e=>{setTargetRole(e.target.value);setTargetUserId("");}}><option>Teacher</option><option>Student</option></select></label><button disabled={busy||!targetUserId} onClick={()=>void assignCourseMember()}>{targetRole==="Teacher"?"Assign teacher":"Enroll student"}</button></div>}<label className="role-field">Chapter<select value={chapterId} onChange={e=>void chooseChapter(e.target.value)}><option value="">Select chapter</option>{chapters.map(c=><option key={c.id} value={c.id}>{c.sequence}. {c.title}</option>)}</select></label>{chapters.map(c=><div className="role-content-row" key={c.id}><strong>{c.sequence}. {c.title}</strong></div>)}{lessons.map(l=><div className="role-content-row" key={l.id}><div><strong>{l.sequence}. {l.title}</strong><p className="panel-muted">{l.durationMinutes} min · {l.isPublished?"Published":"Draft"}</p>{role==="Student"&&<p>{l.content}</p>}</div>{role!=="Student"&&<button className="secondary-button" disabled={busy} onClick={()=>void publishLesson(l)}>{l.isPublished?"Unpublish":"Publish"}</button>}</div>)}{role!=="Student"&&<form className="member-form" onSubmit={createChapter}><label>New chapter<input value={chapterTitle} onChange={e=>setChapterTitle(e.target.value)} required/></label><button disabled={busy}>Add chapter</button></form>}{role!=="Student"&&chapterId&&<form className="member-form" onSubmit={createLesson}><label>Lesson title<input value={lessonTitle} onChange={e=>setLessonTitle(e.target.value)} required/></label><label>Lesson content<textarea value={lessonContent} onChange={e=>setLessonContent(e.target.value)} rows={4} required/></label><button disabled={busy}>Add lesson</button></form>}</>}</article></section>
 {canManage&&<section className="role-grid"><article className="panel"><p className="eyebrow">BATCH MANAGEMENT</p><h3>Batches ({batches.length})</h3>{batches.map(b=><div className="role-content-row" key={b.id}><strong>{b.name}</strong><span className="role-chip">{b.status}</span></div>)}{batches.length>0&&<div className="role-assignment"><label className="role-field">Select batch<select value={activeBatchId} onChange={e=>setActiveBatchId(e.target.value)}>{batches.map(b=><option key={b.id} value={b.id}>{b.name}</option>)}</select></label><label className="role-field">Add member to batch<select value={batchTargetId} onChange={e=>setBatchTargetId(e.target.value)}><option value="">Select member</option>{members.filter(m=>m.role===batchTargetRole).map(m=><option key={m.userId} value={m.userId}>{m.displayName||m.email} · {m.email}</option>)}</select></label><label className="role-field">Member role<select value={batchTargetRole} onChange={e=>{setBatchTargetRole(e.target.value);setBatchTargetId("");}}><option>Student</option><option>Teacher</option></select></label><button disabled={busy||!batchTargetId} onClick={()=>void addBatchMember()}>Add to batch</button></div>}<form className="member-form" onSubmit={createBatch}><label>New batch name<input value={batchName} onChange={e=>setBatchName(e.target.value)} required/></label><button disabled={busy}>Create batch</button></form></article><article className="panel"><p className="eyebrow">INSTITUTION MEMBERS</p><h3>People ({members.length})</h3>{members.slice(0,8).map(m=><div className="role-content-row" key={m.userId}><span>{m.displayName||m.email}</span><span className="role-chip">{m.role}</span></div>)}<form className="member-form" onSubmit={createMemberAccount}><label>Full name<input value={memberName} onChange={e=>setMemberName(e.target.value)} required minLength={2} maxLength={120}/></label><label>Email address<input type="email" value={memberEmail} onChange={e=>setMemberEmail(e.target.value)} required maxLength={256}/></label><label>Initial password<div className="password-control"><input type={showMemberPassword?"text":"password"} value={memberPassword} onChange={e=>setMemberPassword(e.target.value)} required minLength={10} maxLength={128} autoComplete="new-password"/><button type="button" aria-label={showMemberPassword?"Hide initial password":"Show initial password"} aria-pressed={showMemberPassword} onClick={()=>setShowMemberPassword(v=>!v)}>{showMemberPassword?"Hide":"Show"}</button></div></label><label>Role<select value={memberRole} onChange={e=>setMemberRole(e.target.value)}>{(role==="Owner"?["Admin","Teacher","Student","Reviewer"]:["Teacher","Student","Reviewer"]).map(r=><option key={r}>{r}</option>)}</select></label><button type="submit" disabled={busy}>Create account and add member</button></form></article></section>}
 <section className="panel"><p className="eyebrow">LEARNING MATERIALS</p><h3>Course resources</h3>{materials.map(m=><div className="role-content-row" key={m.id}><strong>{m.fileName}</strong><span className="panel-muted">Metadata only</span></div>)}{role!=="Student"&&courseId&&<form className="member-form material-form" onSubmit={registerMaterial}><label>Material title<input value={materialTitle} onChange={e=>setMaterialTitle(e.target.value)} required/></label><label>Storage reference<input value={materialKey} onChange={e=>setMaterialKey(e.target.value)} required/></label><button disabled={busy}>Register material</button></form>}<p className="panel-muted small-note">File metadata can be registered; binary upload, secure download and signed storage URLs are a later storage integration.</p></section>
 </>}
 {notice&&<p className="notice-banner" role="status">{notice}</p>}{error&&<p className="error-banner" role="alert">{error}</p>}<footer className="institution-footer">Virtual Teacher · Role-based LMS workspace · Phase 3</footer></main>;
}
