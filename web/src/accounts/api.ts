export class ApiError extends Error {
  constructor(public readonly status: number, public readonly problem?: Record<string, unknown>) {
    super(`API returned ${status}`);
  }
}

export async function api<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, { ...init, credentials: 'same-origin' });
  if (!response.ok) {
    const problem = response.headers.get('content-type')?.includes('application/problem+json')
      ? await response.json().catch(() => undefined) as Record<string, unknown> | undefined : undefined;
    throw new ApiError(response.status, problem);
  }
  if (response.status === 204 || response.status === 202) return undefined as T;
  return response.json();
}

export async function mutate<T = void>(path: string, method: 'POST' | 'PUT' | 'DELETE', body?: unknown): Promise<T> {
  // Antiforgery request tokens are tied to the current identity. Fetch one after every session change.
  const { token } = await api<{ token: string }>('/api/auth/csrf');
  const headers = new Headers({ 'X-XSRF-TOKEN': token });
  if (body !== undefined) headers.set('Content-Type', 'application/json');
  return api<T>(path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
}

function hasControlCharacters(value: string) {
  return Array.from(value).some(character => character.charCodeAt(0) < 32 || character.charCodeAt(0) === 127);
}

export function localReturnUrl(value: string | null): string {
  if (!value?.startsWith('/') || hasControlCharacters(value)) return '/';
  try {
    const path = decodeURIComponent(value.split(/[?#]/, 1)[0]);
    if (path.startsWith('//') || path.includes('\\') || hasControlCharacters(path)) return '/';
    return value;
  } catch {
    return '/';
  }
}

export function withReturnUrl(path: string, returnUrl: string) {
  return `${path}?${new URLSearchParams({ returnUrl })}`;
}
