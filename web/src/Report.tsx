import { useEffect, useState } from "react";
import { formatDate, request, statusLabel, type CaseStatus, type Summary } from "./api";

function Bars({ title, data }: { title: string; data: Record<string, number> }) {
  const max = Math.max(1, ...Object.values(data));
  return (
    <section className="panel" aria-labelledby={`${title}-h`}>
      <h2 id={`${title}-h`}>{title}</h2>
      <table className="bars">
        <tbody>
          {Object.entries(data).map(([label, n]) => (
            <tr key={label}>
              <th scope="row">{statusLabel(label as CaseStatus)}</th>
              <td><span className="bar" style={{ width: `${(n / max) * 100}%` }} aria-hidden="true" /></td>
              <td className="num">{n}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}

export function Report({ token, onError }: { token: string; onError: (e: unknown) => void }) {
  const [s, setSummary] = useState<Summary | null>(null);
  useEffect(() => { request<Summary>("/api/reports/summary", token).then(setSummary).catch(onError); }, [token, onError]);
  if (!s) return <p>Loading…</p>;
  return (
    <section aria-labelledby="report-title">
      <h1 id="report-title">Service request report</h1>
      <p className="hint">Generated {formatDate(s.generatedAt)}</p>
      <ul className="tiles">
        <li><strong>{s.total}</strong>cases</li>
        <li><strong>{s.open}</strong>open</li>
        <li><strong>{s.overdue}</strong>overdue</li>
        <li><strong>{s.averageResolutionHours ?? "–"}</strong>average hours to resolve</li>
      </ul>
      <div className="two-col">
        <Bars title="By status" data={s.byStatus} />
        <Bars title="Open by department" data={s.openByDepartment} />
      </div>
    </section>
  );
}
