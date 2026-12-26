"use client";

import { useEffect, useState, type ReactNode } from "react";

type Theme = "light" | "ai" | "dark";
const STORAGE_KEY = "vt-global-theme";

export default function ThemeProvider({ children }: { children: ReactNode }) {
  const [theme, setTheme] = useState<Theme>("light");
  const [ready, setReady] = useState(false);

  useEffect(() => {
    let cancelled = false;
    void Promise.resolve().then(() => {
      if (cancelled) return;
      try {
        const saved = window.localStorage.getItem(STORAGE_KEY);
        if (saved === "light" || saved === "ai" || saved === "dark") setTheme(saved);
      } catch { /* Use the default theme when storage is unavailable. */ }
      setReady(true);
    });
    const syncTheme = (event: Event) => {
      const value = (event as CustomEvent<Theme>).detail;
      if (value === "light" || value === "ai" || value === "dark") setTheme(value);
    };
    window.addEventListener("vt-theme-change", syncTheme);
    return () => { cancelled = true; window.removeEventListener("vt-theme-change", syncTheme); };
  }, []);

  useEffect(() => {
    if (!ready) return;
    document.documentElement.dataset.theme = theme;
    try { window.localStorage.setItem(STORAGE_KEY, theme); } catch { /* Ignore storage errors. */ }
  }, [theme, ready]);

  function changeTheme(value: Theme) {
    setTheme(value);
    window.dispatchEvent(new CustomEvent<Theme>("vt-theme-change", { detail: value }));
  }

  return <>
    {children}
    <div className="vt-global-theme" aria-label="Display theme">
      <label htmlFor="vt-global-theme-select">Theme</label>
      <select id="vt-global-theme-select" value={theme} onChange={event => changeTheme(event.target.value as Theme)}>
        <option value="light">Light</option>
        <option value="ai">AI theme</option>
        <option value="dark">Dark</option>
      </select>
    </div>
  </>;
}
