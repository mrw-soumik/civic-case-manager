export type Role = "Resident" | "Agent" | "Supervisor";
export type CaseStatus = "New" | "Triaged" | "InProgress" | "Resolved" | "Closed" | "Rejected";
export type Priority = "Low" | "Normal" | "High" | "Urgent";

export interface UserInfo { userName: string; displayName: string; role: Role; department: string | null }
export interface Session { accessToken: string; expiresAt: string; user: UserInfo }
export interface CaseSummary {
  id: number; reference: string; title: string; category: string; department: string; priority: Priority;
  status: CaseStatus; assignedTo: string | null; createdAt: string; dueAt: string; overdue: boolean;
}
export interface CaseEvent {
  type: "Created" | "Assigned" | "StatusChanged" | "Comment"; actor: string;
  fromStatus: CaseStatus | null; toStatus: CaseStatus | null; note: string | null; at: string;
}
export interface CaseDetail extends CaseSummary {
  description: string; location: string | null; createdBy: string; resolvedAt: string | null; closedAt: string | null;
  version: string; allowedTransitions: CaseStatus[]; canAssign: boolean; events: CaseEvent[];
}
export interface Page<T> { items: T[]; total: number; pageNumber: number; pageSize: number }
export interface Category { category: string; department: string }
export interface Summary {
  generatedAt: string; total: number; open: number; overdue: number;
  byStatus: Record<string, number>; openByDepartment: Record<string, number>; averageResolutionHours: number | null;
}

export class ApiError extends Error {
  constructor(public status: number, message: string, public errors: Record<string, string[]> = {}) {
    super(message);
  }
}

const STORAGE_KEY = "ccm.session";

export function loadSession(): Session | null {
  try {
    const raw = sessionStorage.getItem(STORAGE_KEY);
    const s = raw ? (JSON.parse(raw) as Session) : null;
    return s && new Date(s.expiresAt) > new Date() ? s : null;
  } catch {
    return null; // storage unavailable: just sign in again
  }
}

export function saveSession(s: Session | null) {
  try {
    if (s) sessionStorage.setItem(STORAGE_KEY, JSON.stringify(s));
    else sessionStorage.removeItem(STORAGE_KEY);
  } catch {
    /* storage unavailable */
  }
}

export async function request<T>(path: string, token: string | null, init: { method?: string; body?: unknown } = {}): Promise<T> {
  const res = await fetch(path, {
    method: init.method ?? "GET",
    headers: {
      ...(init.body !== undefined ? { "Content-Type": "application/json" } : {}),
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: init.body !== undefined ? JSON.stringify(init.body) : undefined,
  });
  if (!res.ok) {
    let title = res.statusText || "Request failed";
    let errors: Record<string, string[]> = {};
    try {
      const problem = await res.json();
      title = problem.detail ? `${problem.title}: ${problem.detail}` : problem.title ?? title;
      errors = problem.errors ?? {};
    } catch {
      /* no JSON body */
    }
    throw new ApiError(res.status, title, errors);
  }
  return (await res.json()) as T;
}

export const statusLabel = (s: CaseStatus) => (s === "InProgress" ? "In progress" : s);

export const formatDate = (iso: string | null) =>
  iso ? new Date(iso).toLocaleString("en-CA", { dateStyle: "medium", timeStyle: "short" }) : "";
