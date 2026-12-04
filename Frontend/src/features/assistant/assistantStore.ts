import { create } from 'zustand';
import { useAuthStore } from '../../shared/api/authStore';
import type { AssistantToolUse, AssistantTurn } from './api';

export interface ChatEntry {
  id: string;
  role: 'user' | 'assistant';
  content: string;
  createdAt: string;
  toolsUsed?: AssistantToolUse[];
  elapsedMs?: number;
  /** An answer that failed. Shown in the thread, never sent back as history. */
  isError?: boolean;
}

interface StoredChat {
  ownerId: string;
  entries: ChatEntry[];
}

interface AssistantState {
  ownerId: string | null;
  entries: ChatEntry[];

  /** Loads this user's chat for the session, discarding one left by somebody else. */
  load: (ownerId: string) => void;
  append: (entry: Omit<ChatEntry, 'id' | 'createdAt'>) => void;
  /** Drops a failed answer, so asking again does not leave the error in the thread. */
  remove: (id: string) => void;
  clear: () => void;
}

const STORAGE_KEY = 'shophub.assistant.chat';

/** The backend accepts at most 50 earlier turns of at most 8,000 characters each. */
const MAX_HISTORY_TURNS = 20;
const MAX_TURN_LENGTH = 8000;

/**
 * Session storage, not local storage: answers name customers and orders, so the chat lasts
 * as long as the tab and no longer. Every access is guarded because storage can be
 * unavailable (private windows, blocked site data); the chat then lives in memory only.
 */
const readStored = (): StoredChat | null => {
  try {
    const raw = sessionStorage.getItem(STORAGE_KEY);
    return raw ? (JSON.parse(raw) as StoredChat) : null;
  } catch {
    return null;
  }
};

const writeStored = (chat: StoredChat | null) => {
  try {
    if (chat) {
      sessionStorage.setItem(STORAGE_KEY, JSON.stringify(chat));
    } else {
      sessionStorage.removeItem(STORAGE_KEY);
    }
  } catch {
    // Storage unavailable: the chat still works for as long as the page stays open.
  }
};

const newId = () =>
  typeof crypto !== 'undefined' && 'randomUUID' in crypto
    ? crypto.randomUUID()
    : `${Date.now()}-${Math.random().toString(36).slice(2)}`;

export const useAssistantStore = create<AssistantState>((set, get) => ({
  ownerId: null,
  entries: [],

  load: (ownerId) => {
    const stored = readStored();
    const entries = stored?.ownerId === ownerId ? stored.entries : [];

    if (stored && stored.ownerId !== ownerId) {
      writeStored(null);
    }

    set({ ownerId, entries });
  },

  append: (entry) => {
    const { ownerId, entries } = get();
    const next = [...entries, { ...entry, id: newId(), createdAt: new Date().toISOString() }];

    set({ entries: next });

    if (ownerId) {
      writeStored({ ownerId, entries: next });
    }
  },

  remove: (id) => {
    const { ownerId, entries } = get();
    const next = entries.filter((entry) => entry.id !== id);

    set({ entries: next });

    if (ownerId) {
      writeStored({ ownerId, entries: next });
    }
  },

  clear: () => {
    set({ entries: [] });
    writeStored(null);
  },
}));

/** The earlier turns to send with the next question: successful exchanges only, most recent last. */
export const historyFor = (entries: ChatEntry[]): AssistantTurn[] =>
  entries
    .filter((entry) => !entry.isError)
    .slice(-MAX_HISTORY_TURNS)
    .map((entry) => ({ role: entry.role, content: entry.content.slice(0, MAX_TURN_LENGTH) }));

// Signing out ends the chat, even though the tab stays open.
useAuthStore.subscribe((state, previous) => {
  if (previous.user && !state.user) {
    useAssistantStore.setState({ ownerId: null, entries: [] });
    writeStored(null);
  }
});
