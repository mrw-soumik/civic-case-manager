import { useEffect, useState } from "react";
import { request, type Session, type UserInfo } from "./api";

export function Login({ onSignIn }: { onSignIn: (s: Session) => void }) {
  const [users, setUsers] = useState<UserInfo[]>([]);
  const [password, setPassword] = useState("");
  const [error, setError] = useState("");

  useEffect(() => {
    request<UserInfo[]>("/api/auth/demo-users", null)
      .then(setUsers)
      .catch(() => setError("Demo sign-in is not available on this server."));
  }, []);

  async function signIn(userName: string) {
    setError("");
    try {
      onSignIn(await request<Session>("/api/auth/token", null, { method: "POST", body: { userName, password } }));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Sign-in failed");
    }
  }

  return (
    <main id="main" className="login">
      <h1>Civic Case Manager</h1>
      <p>Service requests from intake to resolution: routing, assignment, audit history and reporting.</p>
      <label htmlFor="password">Demo password</label>
      <input id="password" type="password" value={password} onChange={(e) => setPassword(e.target.value)}
        autoComplete="current-password" aria-describedby="password-hint" />
      <p id="password-hint" className="hint">The local demo password is "demo".</p>
      <p role="alert" className="error">{error}</p>
      <h2>Sign in as</h2>
      <ul className="user-list">
        {users.map((u) => (
          <li key={u.userName}>
            <button onClick={() => signIn(u.userName)} disabled={!password}>
              <strong>{u.displayName}</strong>
              <span>{u.role}{u.department ? ` · ${u.department}` : ""}</span>
            </button>
          </li>
        ))}
      </ul>
    </main>
  );
}
