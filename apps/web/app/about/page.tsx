import PublicInfoPage from "../../components/PublicInfoPage";

export default function AboutPage() {
  return <PublicInfoPage
    eyebrow="ABOUT THE COMPANY"
    title="Virtual Teacher & Interviewer"
    intro="Virtual Teacher is an education technology product in development. Our goal is to help schools, coaching centres, institutions and independent learners bring course delivery, teacher workflows and AI-assisted learning together in one accessible platform."
    sections={[
      { title: "Our mission", body: "Make quality learning support easier to access by combining structured courses, clear explanations, practice and responsible AI assistance." },
      { title: "What we are building", body: "A multi-tenant learning platform with separate workspaces for institution owners, administrators, teachers and students. Institutions can organise members, courses, chapters, lessons and batches." },
      { title: "AI-assisted teaching", body: "Our roadmap includes an AI teaching assistant, learning notes, question answering and interview practice. Advanced live teaching, speech interaction and realistic digital-human features are still under development." },
      { title: "Who it is for", body: "The product is being designed for educational institutions, teachers, training teams and learners who need a more organised way to teach, study and practise." },
      { title: "Product status", body: "Virtual Teacher is currently in an early development and testing stage. Features shown on this site may be incomplete; we do not claim that planned features are already available." }
    ]}
  />;
}
