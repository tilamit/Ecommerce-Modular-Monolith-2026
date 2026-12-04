import { beforeEach, describe, expect, it } from 'vitest';
import { useAuthStore } from '../../shared/api/authStore';
import type { UserProfile } from '../../shared/api/types';
import { historyFor, useAssistantStore, type ChatEntry } from './assistantStore';

const profile = (id: string) => ({ id, firstName: 'Site', permissions: [] }) as unknown as UserProfile;

const entry = (role: ChatEntry['role'], content: string, isError = false): ChatEntry => ({
  id: `${role}-${content}`,
  role,
  content,
  createdAt: '2026-12-04T10:00:00Z',
  isError,
});

describe('assistant chat store', () => {
  beforeEach(() => {
    useAssistantStore.setState({ ownerId: null, entries: [] });
    useAuthStore.setState({ user: null });
  });

  it('keeps the chat across a reload of the page for the same user', () => {
    const store = useAssistantStore.getState();
    store.load('admin-1');
    store.append({ role: 'user', content: 'How many orders?' });

    useAssistantStore.setState({ ownerId: null, entries: [] });
    useAssistantStore.getState().load('admin-1');

    expect(useAssistantStore.getState().entries.map((e) => e.content)).toEqual(['How many orders?']);
  });

  it("never shows one user's chat to another user in the same tab", () => {
    useAssistantStore.getState().load('admin-1');
    useAssistantStore.getState().append({ role: 'user', content: 'private question' });

    useAssistantStore.getState().load('admin-2');

    expect(useAssistantStore.getState().entries).toEqual([]);
    expect(sessionStorage.getItem('shophub.assistant.chat')).toBeNull();
  });

  it('forgets the chat on sign-out', () => {
    useAuthStore.setState({ user: profile('admin-1') });
    useAssistantStore.getState().load('admin-1');
    useAssistantStore.getState().append({ role: 'user', content: 'question' });

    useAuthStore.setState({ user: null });

    expect(useAssistantStore.getState().entries).toEqual([]);
    expect(sessionStorage.getItem('shophub.assistant.chat')).toBeNull();
  });

  it('clears everything on a new chat', () => {
    useAssistantStore.getState().load('admin-1');
    useAssistantStore.getState().append({ role: 'user', content: 'question' });

    useAssistantStore.getState().clear();

    expect(useAssistantStore.getState().entries).toEqual([]);
    expect(sessionStorage.getItem('shophub.assistant.chat')).toBeNull();
  });
});

describe('historyFor', () => {
  it('sends earlier exchanges but never a failed answer', () => {
    const history = historyFor([
      entry('user', 'q1'),
      entry('assistant', 'a1'),
      entry('user', 'q2'),
      entry('assistant', 'could not reach the model', true),
    ]);

    expect(history).toEqual([
      { role: 'user', content: 'q1' },
      { role: 'assistant', content: 'a1' },
      { role: 'user', content: 'q2' },
    ]);
  });

  it('caps the number of turns sent, keeping the most recent', () => {
    const many = Array.from({ length: 30 }, (_, i) => entry(i % 2 === 0 ? 'user' : 'assistant', `m${i}`));

    const history = historyFor(many);

    expect(history).toHaveLength(20);
    expect(history.at(-1)?.content).toBe('m29');
  });
});
