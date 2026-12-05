import { useCallback, useEffect, useState } from "react";
import { ApiError, loadSession, saveSession, type Session } from "./api";
import { Login } from "./Login";
import { CaseList } from "./CaseList";
import { CaseView } from "./CaseView";
import { NewCase } from "./NewCase";
import { Report } from "./Report";

type Route = { name: "list" } | { name: "case"; id: number } | { name: "new" } | { name: "report" };

function parseHash(hash: string): Route {
  const m = hash.match(/^#\/cases\/(\d+)$/);
  if (m) return { name: "case", id: Number(m[1]) };
  if (hash === "#/new") return { name: "new" };
  if (hash === "#/report") return { name: "report" };
  return { name: "list" };
}

export function App() {
  const [session, setSession] = useState<Session | null>(loadSession);
  const [route, setRoute] = useState<Route>(() => parseHash(location.hash));

  useEffect(() => {
    const onHash = () => setRoute(parseHash(location.hash));
    window.addEventListener("hashchange", onHash);
    return () => window.removeEventListener("hashchange", onHash);
  }, []);

  const signIn = (s: Session) => { saveSession(s); setSession(s); location.hash = "#/cases"; };
  const signOut = useCallback(() => { saveSession(null); setSession(null); }, []);
  // An expired or rejected token sends the user back to sign in. Stable, so effects don't refetch in a loop.
  const onError = useCallback((e: unknown) => { if (e instanceof ApiError && e.status === 401) signOut(); }, [signOut]);

  if (!session) return <Login onSignIn={signIn} />;
  const { user, accessToken: token } = session;

  return (
    <>
      <header className="topbar">
        <a className="brand" href="#/cases">Civic Case Manager</a>
        <nav aria-label="Main">
          <a href="#/cases" aria-current={route.name === "list" ? "page" : undefined}>Cases</a>
          <a href="#/new" aria-current={route.name === "new" ? "page" : undefined}>New request</a>
          {user.role === "Supervisor" && (
            <a href="#/report" aria-current={route.name === "report" ? "page" : undefined}>Report</a>
          )}
        </nav>
        <div className="who">
          <span>{user.displayName} · {user.role}{user.department ? `, ${user.department}` : ""}</span>
          <button className="link" onClick={signOut}>Sign out</button>
        </div>
      </header>
      <main id="main">
        {route.name === "list" && <CaseList token={token} user={user} onError={onError} />}
        {route.name === "case" && <CaseView key={route.id} id={route.id} token={token} onError={onError} />}
        {route.name === "new" && <NewCase token={token} user={user} onError={onError} />}
        {route.name === "report" && <Report token={token} onError={onError} />}
      </main>
      <footer className="footer">Synthetic demo data. Independent portfolio project.</footer>
    </>
  );
}
