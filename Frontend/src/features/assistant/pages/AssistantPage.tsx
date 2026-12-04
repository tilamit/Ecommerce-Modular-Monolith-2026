import { useEffect, useRef } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { AlertTriangle, MessageSquarePlus, Sparkles } from 'lucide-react';
import { useAuthStore } from '../../../shared/api/authStore';
import { ApiError } from '../../../shared/api/httpClient';
import { Button } from '../../../shared/components/ui/Button';
import { askAssistant, fetchAssistantStatus } from '../api';
import { historyFor, useAssistantStore, type ChatEntry } from '../assistantStore';
import { ChatBubble, ThinkingBubble, toolLabel } from '../components/ChatBubble';
import { Composer } from '../components/Composer';

const SUGGESTIONS = [
  'Which customer has the highest purchases, and what did they buy?',
  'Who are our most frequent buyers?',
  'How many guest orders do we have, and how much did guests spend?',
  'What are our best-selling products by units, and how much stock is left?',
  'Which category brings in the most revenue?',
  'Which products are purchased the most in each category?',
  'Which products are running low on stock?',
  'What share of our customers come back to buy again?',
];

/** Clients branch on the ProblemDetails code, never on the message. */
const describeError = (error: unknown): string => {
  if (error instanceof ApiError) {
    switch (error.code) {
      case 'assistant_not_configured':
        return 'The assistant is not set up yet: the server has no model API key. Ask whoever runs the server to configure Assistant:ApiKey.';
      case 'assistant_busy':
        return 'The assistant is busy right now. Wait a few seconds and try again.';
      case 'assistant_timeout':
        return 'That took too long to answer. Try a narrower question, for example a shorter date range.';
      case 'validation_failed':
        return 'That question could not be sent. Keep it under 1,000 characters.';
      default:
        if (error.status === 429) {
          return 'You have asked a lot of questions in a short time. Wait a minute and try again.';
        }

        return error.message || 'The assistant could not answer. Try again in a moment.';
    }
  }

  return 'The assistant could not be reached. Check your connection and try again.';
};

export const AssistantPage = () => {
  const userId = useAuthStore((state) => state.user?.id);
  const firstName = useAuthStore((state) => state.user?.firstName);
  const { entries, load, append, remove, clear } = useAssistantStore();
  const transcriptRef = useRef<HTMLDivElement>(null);
  const abortRef = useRef<AbortController | null>(null);

  useEffect(() => {
    if (userId) {
      load(userId);
    }
  }, [userId, load]);

  // A question still in flight when the page is left is abandoned, not left to land later.
  useEffect(() => () => abortRef.current?.abort(), []);

  const status = useQuery({
    queryKey: ['assistant', 'status'],
    queryFn: ({ signal }) => fetchAssistantStatus(signal),
    staleTime: 5 * 60_000,
  });

  const ask = useMutation({
    mutationFn: ({ question, earlier }: { question: string; earlier: ChatEntry[] }) => {
      abortRef.current = new AbortController();
      return askAssistant(question, historyFor(earlier), abortRef.current.signal);
    },
    onSuccess: (answer) =>
      append({
        role: 'assistant',
        content: answer.answer,
        toolsUsed: answer.toolsUsed,
        elapsedMs: answer.elapsedMs,
      }),
    onError: (error) => {
      if (error instanceof ApiError && error.isCancelled) {
        return;
      }

      if (error instanceof DOMException && error.name === 'AbortError') {
        return;
      }

      append({ role: 'assistant', content: describeError(error), isError: true });
    },
  });

  useEffect(() => {
    const transcript = transcriptRef.current;

    if (transcript) {
      transcript.scrollTo({ top: transcript.scrollHeight, behavior: 'smooth' });
    }
  }, [entries.length, ask.isPending]);

  const send = (question: string) => {
    const earlier = useAssistantStore.getState().entries;
    append({ role: 'user', content: question });
    ask.mutate({ question, earlier });
  };

  /** Re-asks the question that failed, without repeating it in the thread. */
  const retry = (failed: ChatEntry) => {
    const all = useAssistantStore.getState().entries;
    const index = all.findIndex((entry) => entry.id === failed.id);
    const question = all
      .slice(0, index)
      .toReversed()
      .find((entry) => entry.role === 'user');

    remove(failed.id);

    if (question) {
      const earlier = all.slice(0, all.indexOf(question));
      ask.mutate({ question: question.content, earlier });
    }
  };

  const newChat = () => {
    abortRef.current?.abort();
    ask.reset();
    clear();
  };

  const notConfigured = status.data?.configured === false;
  const lastEntry = entries.at(-1);

  return (
    <div className="flex h-[calc(100dvh-8rem)] min-h-[32rem] flex-col overflow-hidden rounded-2xl border border-border-subtle bg-surface shadow-sm">
      <header className="flex flex-wrap items-center justify-between gap-3 border-b border-border-subtle bg-gradient-to-r from-brand-500/10 to-surface px-4 py-3 sm:px-6">
        <div className="flex items-center gap-3">
          <span className="flex size-10 items-center justify-center rounded-xl bg-brand-600 text-white shadow-sm" aria-hidden="true">
            <Sparkles className="size-5" />
          </span>
          <div>
            <h1 className="text-lg font-semibold text-content">AI Assistant</h1>
            <p className="text-xs text-content-muted">
              Answers from live store data
              {status.data?.model ? ` · ${status.data.model}` : ''}
            </p>
          </div>
        </div>

        <Button
          variant="secondary"
          size="sm"
          leadingIcon={<MessageSquarePlus className="size-4" aria-hidden="true" />}
          onClick={newChat}
          disabled={entries.length === 0 && !ask.isPending}
        >
          New chat
        </Button>
      </header>

      {notConfigured && (
        <div role="alert" className="flex items-start gap-2 border-b border-warning/40 bg-warning/10 px-4 py-2.5 text-sm text-content sm:px-6">
          <AlertTriangle className="mt-0.5 size-4 shrink-0 text-warning" aria-hidden="true" />
          The assistant has no model API key on the server yet, so questions will not be answered.
        </div>
      )}

      <div
        ref={transcriptRef}
        role="log"
        aria-live="polite"
        aria-label="Conversation with the assistant"
        className="flex-1 overflow-y-auto px-4 py-6 sm:px-6"
      >
        {entries.length === 0 && !ask.isPending && (
          <div className="mx-auto flex max-w-2xl flex-col items-center py-6 text-center">
            <span className="flex size-14 items-center justify-center rounded-2xl bg-brand-500/15 text-brand-600" aria-hidden="true">
              <Sparkles className="size-7" />
            </span>
            <h2 className="mt-4 text-xl font-semibold text-content">
              {firstName ? `Hi ${firstName}, what would you like to know?` : 'What would you like to know?'}
            </h2>
            <p className="mt-1 max-w-md text-sm text-content-muted">
              Ask in plain English about products, inventory stock, categories, orders, customers or sales. Follow-up
              questions remember this chat until you close the tab or sign out.
            </p>

            <div className="mt-6 grid w-full gap-2 sm:grid-cols-2">
              {SUGGESTIONS.map((suggestion) => (
                <button
                  key={suggestion}
                  type="button"
                  onClick={() => send(suggestion)}
                  disabled={notConfigured}
                  className="rounded-xl border border-border-subtle bg-surface-raised px-4 py-3 text-left text-sm text-content transition-colors hover:border-brand-400 hover:bg-brand-500/10 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  {suggestion}
                </button>
              ))}
            </div>

            {status.data && status.data.tools.length > 0 && (
              <p className="mt-6 text-xs text-content-muted">
                Can look up: {status.data.tools.map(toolLabel).join(', ')}
              </p>
            )}
          </div>
        )}

        <ol className="space-y-5">
          {entries.map((entry) => (
            <ChatBubble
              key={entry.id}
              entry={entry}
              onRetry={entry.isError && entry.id === lastEntry?.id && !ask.isPending ? () => retry(entry) : undefined}
            />
          ))}

          {ask.isPending && <ThinkingBubble />}
        </ol>
      </div>

      <Composer onSend={send} disabled={ask.isPending || notConfigured} />
    </div>
  );
};
