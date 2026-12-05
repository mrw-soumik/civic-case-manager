import { useEffect, useState } from "react";
import { formatDate, request, statusLabel, type CaseStatus, type CaseSummary, type Page, type UserInfo } from "./api";

const STATUSES: CaseStatus[] = ["New", "Triaged", "InProgress", "Resolved", "Closed", "Rejected"];

export function CaseList({ token, user, onError }: { token: string; user: UserInfo; onError: (e: unknown) => void }) {
  const [status, setStatus] = useState("");
  const [overdue, setOverdue] = useState(false);
  const [q, setQ] = useState("");
  const [page, setPage] = useState(1);
  const [data, setData] = useState<Page<CaseSummary> | null>(null);
  const [error, setError] = useState("");

  useEffect(() => {
    const params = new URLSearchParams({ page: String(page), pageSize: "10" });
    if (status) params.set("status", status);
    if (overdue) params.set("overdue", "true");
    if (q.trim()) params.set("q", q.trim());
    request<Page<CaseSummary>>(`/api/cases?${params}`, token)
      .then((d) => { setData(d); setError(""); })
      .catch((e) => { setError(e.message); onError(e); });
  }, [token, status, overdue, q, page, onError]);

  const scope = user.role === "Resident" ? "Your requests" : user.role === "Agent" ? `${user.department} cases` : "All cases";
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1;

  return (
    <section aria-labelledby="list-title">
      <h1 id="list-title">{scope}</h1>
      <form className="filters" onSubmit={(e) => e.preventDefault()}>
        <label>Status
          <select value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
            <option value="">Any</option>
            {STATUSES.map((s) => <option key={s} value={s}>{statusLabel(s)}</option>)}
          </select>
        </label>
        <label className="check">
          <input type="checkbox" checked={overdue} onChange={(e) => { setOverdue(e.target.checked); setPage(1); }} />
          Overdue only
        </label>
        <label>Search titles
          <input type="search" value={q} onChange={(e) => { setQ(e.target.value); setPage(1); }} />
        </label>
      </form>
      <p role="alert" className="error">{error}</p>
      {data && (
        <>
          <table>
            <caption>{data.total} {data.total === 1 ? "case" : "cases"}</caption>
            <thead>
              <tr><th scope="col">Reference</th><th scope="col">Request</th><th scope="col">Department</th>
                <th scope="col">Priority</th><th scope="col">Status</th><th scope="col">Due</th></tr>
            </thead>
            <tbody>
              {data.items.map((c) => (
                <tr key={c.id}>
                  <td><a href={`#/cases/${c.id}`}>{c.reference}</a></td>
                  <td>{c.title}<span className="sub">{c.category}</span></td>
                  <td>{c.department}</td>
                  <td>{c.priority}</td>
                  <td><span className={`badge s-${c.status}`}>{statusLabel(c.status)}</span></td>
                  <td>{formatDate(c.dueAt)}{c.overdue && <span className="badge overdue">Overdue</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <nav className="pager" aria-label="Pages">
            <button onClick={() => setPage(page - 1)} disabled={page <= 1}>Previous</button>
            <span>Page {page} of {pages}</span>
            <button onClick={() => setPage(page + 1)} disabled={page >= pages}>Next</button>
          </nav>
        </>
      )}
    </section>
  );
}
