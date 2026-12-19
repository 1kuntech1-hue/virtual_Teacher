import { redirect } from "next/navigation";

export default function HomePage() {
  // The product entry point is authentication, not the internal AI chat sandbox.
  redirect("/owner");
}
