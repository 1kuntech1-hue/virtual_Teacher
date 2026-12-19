import Link from "next/link";
type Props={eyebrow:string;title:string;intro:string;sections:{title:string;body:string}[]};
export default function PublicInfoPage({eyebrow,title,intro,sections}:Props){
 return <main className="public-page"><section className="public-card public-card-wide"><Link href="/" className="public-brand">← Virtual Teacher</Link><p className="eyebrow">{eyebrow}</p><h1>{title}</h1><p>{intro}</p><div className="public-info-grid">{sections.map(s=><article key={s.title}><h2>{s.title}</h2><p>{s.body}</p></article>)}</div><div className="public-links"><Link href="/courses">Explore courses</Link><Link href="/support">Contact support</Link><Link href="/owner">Sign in</Link></div></section></main>;
}
