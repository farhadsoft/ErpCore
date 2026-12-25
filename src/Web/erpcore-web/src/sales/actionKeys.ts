import { ForbiddenError } from '../auth/apiFetch'
import { ProblemError } from '../metadata/api'

/**
 * Whether a failed command may still have been done: the network broke, the answer could not be read, the server failed (5xx) or
 * is still at it. A plain `Error` is the session's own: the server refused the request, or it never left.
 */
export const answerLost = (cause: unknown): boolean =>
  cause instanceof ProblemError
    ? cause.status >= 500 || cause.code === 'idempotency.in_progress'
    : cause instanceof TypeError || cause instanceof SyntaxError || cause instanceof DOMException

/**
 * One `Idempotency-Key` per user action. The same action tried again reuses its key, so a command whose answer was lost is replayed
 * by the server instead of run a second time. The server stores a definitive refusal (4xx) under the key too, so after one the next
 * try takes a new key; only "still running" keeps it.
 */
export class ActionKeys {
  private readonly keys = new Map<string, string>()

  async run<T>(action: string, call: (key: string) => Promise<T>): Promise<T> {
    const key = this.keys.get(action) ?? crypto.randomUUID()
    this.keys.set(action, key)
    try {
      const result = await call(key)
      this.keys.delete(action)
      return result
    } catch (cause) {
      const refused =
        cause instanceof ForbiddenError ||
        (cause instanceof ProblemError && cause.status < 500 && cause.code !== 'idempotency.in_progress')
      if (refused) this.keys.delete(action)
      throw cause
    }
  }
}
