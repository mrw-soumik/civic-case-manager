import { useEffect, useState } from "react";
import { ApiError, formatDate, request, statusLabel, type CaseDetail, type CaseEvent, type CaseStatus, type UserInfo } from "./api";

const ACTION_LABEL: Partial<Record<CaseStatus, string>> = {
  InProgress: "Start work", Resolved: "Mark resolved", Closed: "Close case", Rejected: "Reject",
};

function describe(e: CaseEvent) {
  switch (e.type) {
    case "Created": return "Submitted the request";
    case "Assigned": return `Assigned to ${e.note}`;
    case "StatusChanged": return `${statusLabel(e.fromStatus!)} → ${statusLabel(e.toStatus!)}`;
    default: return "Comment";
  }
}

export function CaseView({ id, token, onError }: { id: number; token: string; onError: (e: unknown) => void }) {
  const [c, setCase] = useState<CaseDetail | null>(null);
  const [agents, setAgents] = useState<UserInfo[]>([]);
  const [note, setNote] = useState("");
  const [comment, setComment] = useState("");
  const [assignee, setAssignee] = useState("");
  const [message, setMessage] = useState("");

  useEffect(() => {
    request<CaseDetail>(`/api/cases/${id}`, token).then(setCase).catch((e) => { setMessage(e.message); onError(e); });
    request<UserInfo[]>("/api/auth/demo-users", null).then((u) => setAgents(u.filter((x) => x.role === "Agent"))).catch(() => {});
  }, [id, token, onError]);

  async function act(path: string, body: unknown, done: () => void) {
    setMessage("");
    try {
      setCase(await request<CaseDetail>(`/api/cases/${id}/${path}`, token, { method: "POST", body }));
      done();
    } catch (e) {
      const details = e instanceof ApiError ? Object.values(e.errors).flat().join(" ") : "";
      setMessage([e instanceof Error ? e.message : "Something went wrong", details].filter(Boolean).join(" "));
      onError(e);
    }
  }

  if (!c) return <p role="alert" className="error">{message || "Loading…"}</p>;
  const departmentAgents = agents.filter((a) => a.department === c.department);

  return (
    <article aria-labelledby="case-title">
      <p><a href="#/cases">← All cases</a></p>
      <h1 id="case-title">{c.reference}: {c.title}</h1>
      <p className="meta">
        <span className={`badge s-${c.status}`}>{statusLabel(c.status)}</span>
        {c.overdue && <span className="badge overdue">Overdue</span>}
        <span>{c.priority} priority</span>
      </p>
      <dl className="facts">
        <div><dt>Category</dt><dd>{c.category}</dd></div>
        <div><dt>Department</dt><dd>{c.department}</dd></div>
        <div><dt>Location</dt><dd>{c.location ?? "Not given"}</dd></div>
        <div><dt>Submitted by</dt><dd>{c.createdBy}</dd></div>
        <div><dt>Assigned to</dt><dd>{c.assignedTo ?? "Unassigned"}</dd></div>
        <div><dt>Submitted</dt><dd>{formatDate(c.createdAt)}</dd></div>
        <div><dt>Service target</dt><dd>{formatDate(c.dueAt)}</dd></div>
        {c.resolvedAt && <div><dt>Resolved</dt><dd>{formatDate(c.resolvedAt)}</dd></div>}
      </dl>
      <p className="description">{c.description}</p>

      <p role="alert" className="error">{message}</p>

      {(c.allowedTransitions.length > 0 || c.canAssign) && (
        <section className="panel" aria-labelledby="actions-title">
          <h2 id="actions-title">Actions</h2>
          {c.canAssign && (
            <form className="row" onSubmit={(e) => { e.preventDefault(); act("assignment", { assignee, version: c.version }, () => setAssignee("")); }}>
              <label>Assign to
                <select value={assignee} onChange={(e) => setAssignee(e.target.value)} required>
                  <option value="">Choose an agent in {c.department}</option>
                  {departmentAgents.map((a) => <option key={a.userName} value={a.userName}>{a.displayName}</option>)}
                </select>
              </label>
              <button type="submit">Assign</button>
            </form>
          )}
          {c.allowedTransitions.length > 0 && (
            <>
              <label htmlFor="note">Note (required to resolve, reject or reopen)</label>
              <textarea id="note" value={note} onChange={(e) => setNote(e.target.value)} rows={2} maxLength={2000} />
              <div className="row">
                {c.allowedTransitions.map((to) => (
                  <button key={to} onClick={() => act("transitions", { to, note: note || null, version: c.version }, () => setNote(""))}>
                    {to === "InProgress" && c.status === "Resolved" ? "Reopen" : ACTION_LABEL[to] ?? statusLabel(to)}
                  </button>
                ))}
              </div>
            </>
          )}
        </section>
      )}

      <section aria-labelledby="history-title">
        <h2 id="history-title">History</h2>
        <ol className="timeline">
          {c.events.map((e, i) => (
            <li key={i}>
              <strong>{describe(e)}</strong>
              <span className="sub">{e.actor} · {formatDate(e.at)}</span>
              {e.note && e.type !== "Assigned" && <p>{e.note}</p>}
            </li>
          ))}
        </ol>
        <form onSubmit={(e) => { e.preventDefault(); act("comments", { text: comment }, () => setComment("")); }}>
          <label htmlFor="comment">Add a comment</label>
          <textarea id="comment" value={comment} onChange={(e) => setComment(e.target.value)} rows={2} maxLength={2000} required />
          <button type="submit">Add comment</button>
        </form>
      </section>
    </article>
  );
}
