import { useEffect, useState } from "react";
import { ApiError, request, type CaseDetail, type Category, type UserInfo } from "./api";

export function NewCase({ token, user, onError }: { token: string; user: UserInfo; onError: (e: unknown) => void }) {
  const [categories, setCategories] = useState<Category[]>([]);
  const [form, setForm] = useState({ title: "", description: "", category: "", location: "", priority: "Normal" });
  const [errors, setErrors] = useState<Record<string, string[]>>({});
  const [message, setMessage] = useState("");

  useEffect(() => {
    request<Category[]>("/api/categories", token).then(setCategories).catch(onError);
  }, [token, onError]);

  const set = (key: keyof typeof form) => (e: { target: { value: string } }) => setForm({ ...form, [key]: e.target.value });
  const department = categories.find((c) => c.category === form.category)?.department;

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setErrors({});
    setMessage("");
    try {
      const body = { ...form, priority: user.role === "Resident" ? null : form.priority, location: form.location || null };
      const created = await request<CaseDetail>("/api/cases", token, { method: "POST", body });
      location.hash = `#/cases/${created.id}`;
    } catch (err) {
      if (err instanceof ApiError) { setErrors(err.errors); setMessage(err.message); }
      onError(err);
    }
  }

  const fieldError = (key: string) => errors[key]?.length ? <span className="field-error">{errors[key].join(" ")}</span> : null;

  return (
    <section aria-labelledby="new-title">
      <h1 id="new-title">New service request</h1>
      <form className="stack" onSubmit={submit} noValidate>
        <label>Category
          <select value={form.category} onChange={set("category")} required>
            <option value="">Choose a category</option>
            {categories.map((c) => <option key={c.category} value={c.category}>{c.category}</option>)}
          </select>
          {department && <span className="hint">Goes to {department}.</span>}
          {fieldError("category")}
        </label>
        <label>Title
          <input value={form.title} onChange={set("title")} minLength={5} maxLength={120} required />
          {fieldError("title")}
        </label>
        <label>Description
          <textarea value={form.description} onChange={set("description")} rows={4} minLength={10} maxLength={2000} required />
          {fieldError("description")}
        </label>
        <label>Location (optional)
          <input value={form.location} onChange={set("location")} maxLength={200} />
        </label>
        {user.role !== "Resident" && (
          <label>Priority
            <select value={form.priority} onChange={set("priority")}>
              {["Low", "Normal", "High", "Urgent"].map((p) => <option key={p}>{p}</option>)}
            </select>
          </label>
        )}
        <p role="alert" className="error">{message}</p>
        <button type="submit">Submit request</button>
      </form>
    </section>
  );
}
