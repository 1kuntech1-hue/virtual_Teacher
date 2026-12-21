"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";

const API=(process.env.NEXT_PUBLIC_PLATFORM_API_URL??"http://localhost:8080").replace(/\/$/,"");
type StudentProfile={id:string;email:string;displayName:string;role:string};
type EnrolledCourse={courseId:string;title:string;description:string;institution:string;teacher:string;enrolledAtUtc:string};

export default function StudentDashboard(){
 const router=useRouter();
 const [profile,setProfile]=useState<StudentProfile|null>(null);
 const [loading,setLoading]=useState(true);
 const [error,setError]=useState("");
 const [enrolled,setEnrolled]=useState<EnrolledCourse[]>([]);
 useEffect(()=>{let cancelled=false;(async()=>{try{
  const response=await fetch(API+"/api/v1/me",{credentials:"include",cache:"no-store"});
  if(response.status===401){router.replace("/");return;}
  const data=await response.json().catch(()=>null);
  if(!response.ok)throw new Error(data?.detail??"Could not load your student account.");
  if(data.role!=="Student"){router.replace(data.role==="Owner"?"/owner":data.role==="Admin"?"/admin":data.role==="Teacher"?"/teacher":"/");return;}
  if(!cancelled)setProfile(data as StudentProfile);
  const coursesResponse=await fetch(API+"/api/v1/student/courses",{credentials:"include",cache:"no-store"});
  if(coursesResponse.ok){const rows=await coursesResponse.json();if(!cancelled)setEnrolled(rows as EnrolledCourse[]);}
 }catch(e){if(!cancelled)setError(e instanceof Error?e.message:"Unable to load your dashboard.");}
 finally{if(!cancelled)setLoading(false);}
 })();return()=>{cancelled=true;};},[router]);
 async function signOut(){try{
  const tokenResponse=await fetch(API+"/api/v1/auth/csrf",{credentials:"include",cache:"no-store"});
  const tokenData=await tokenResponse.json();
  await fetch(API+"/api/v1/auth/logout",{method:"POST",credentials:"include",headers:{"X-CSRF-TOKEN":tokenData.requestToken}});
 }finally{router.replace("/");router.refresh();}}
 if(loading)return <main className="role-shell"><section className="panel"><p className="panel-muted">Loading your student workspace…</p></section></main>;
 if(!profile)return <main className="role-shell"><section className="panel"><h2>Unable to open your dashboard</h2><p className="panel-muted">{error||"Please sign in again."}</p><Link className="auth-primary" href="/">Return to sign in</Link></section></main>;
 return <main className="role-shell">
  <header className="role-header"><Link href="/" className="institution-brand">VT</Link><div><p className="eyebrow">VIRTUAL TEACHER · STUDENT SPACE</p><h1>My learning dashboard</h1></div><nav><Link href="/courses">Explore courses</Link><button className="secondary-button" onClick={()=>void signOut()}>Sign out</button></nav></header>
  <section className="role-welcome"><div><p className="eyebrow">WELCOME TO YOUR LEARNING SPACE</p><h2>Hello, {profile.displayName}.</h2><p className="panel-muted">Your courses, virtual-teacher lessons and learning progress will be organised here.</p></div><span className="role-chip">Student</span></section>
  {error&&<p className="auth-feedback error" role="alert">{error}</p>}
  <section className="role-grid">
   <article className="panel"><p className="eyebrow">COURSE DISCOVERY</p><h3>Find your next course</h3><p className="panel-muted">Explore available learning content and choose what you want to study.</p><Link className="auth-primary" href="/courses">Browse courses <span>→</span></Link></article>
   <article className="panel"><p className="eyebrow">MY LEARNING</p><h3>Your learning space is ready</h3><p className="panel-muted">Your enrolled courses and instructors appear below.</p><p className="role-chip">{enrolled.length} active course{enrolled.length===1?"":"s"}</p></article>
   <article className="panel"><p className="eyebrow">LEARN WITH A VIRTUAL TEACHER</p><h3>Learn at your own pace</h3><p className="panel-muted">The student workspace is the home for avatar-led lessons, study notes, assessments and real-time AI teaching as those learning services are connected.</p></article>
   <article className="panel"><p className="eyebrow">ACCOUNT</p><h3>{profile.displayName}</h3><p className="panel-muted">{profile.email}</p><p className="role-chip">Student account</p></article>
  </section>
 </main>;
}
