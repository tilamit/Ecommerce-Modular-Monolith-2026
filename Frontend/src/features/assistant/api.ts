import { api } from '../../shared/api/httpClient';

/** Mirrors the backend's AssistantTurn. Only the two conversational roles are accepted. */
export interface AssistantTurn {
  role: 'user' | 'assistant';
  content: string;
}

export interface AssistantToolUse {
  name: string;
  succeeded: boolean;
}

export interface AssistantAnswer {
  answer: string;
  toolsUsed: AssistantToolUse[];
  model: string;
  elapsedMs: number;
}

export interface AssistantStatus {
  configured: boolean;
  model: string;
  tools: string[];
}

export const fetchAssistantStatus = (signal?: AbortSignal) =>
  api.get<AssistantStatus>('/api/v1/assistant/status', { signal });

/**
 * Asks one question. The server keeps no conversation, so the earlier turns of this chat
 * travel with every question; that is what lets "and what about last week?" make sense.
 */
export const askAssistant = (question: string, history: AssistantTurn[], signal?: AbortSignal) =>
  api.post<AssistantAnswer>('/api/v1/assistant/ask', { question, history }, { signal });
