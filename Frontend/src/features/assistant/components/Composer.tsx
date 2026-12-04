import { useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react';
import { SendHorizontal } from 'lucide-react';
import { cn } from '../../../shared/lib/cn';

/** The backend rejects longer questions (AskAssistantRequestValidator). */
export const MAX_QUESTION_LENGTH = 1000;

interface ComposerProps {
  onSend: (question: string) => void;
  disabled?: boolean;
}

/** Enter sends, Shift+Enter starts a new line; the box grows with what is typed. */
export const Composer = ({ onSend, disabled = false }: ComposerProps) => {
  const [value, setValue] = useState('');
  const textareaRef = useRef<HTMLTextAreaElement>(null);
  const trimmed = value.trim();
  const canSend = !disabled && trimmed.length > 0 && value.length <= MAX_QUESTION_LENGTH;

  useEffect(() => {
    const textarea = textareaRef.current;

    if (textarea) {
      textarea.style.height = 'auto';
      textarea.style.height = `${Math.min(textarea.scrollHeight, 200)}px`;
    }
  }, [value]);

  // Focus returns to the box once an answer arrives, so the next question can be typed straight away.
  useEffect(() => {
    if (!disabled) {
      textareaRef.current?.focus();
    }
  }, [disabled]);

  const submit = (event?: FormEvent) => {
    event?.preventDefault();

    if (canSend) {
      onSend(trimmed);
      setValue('');
    }
  };

  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
      event.preventDefault();
      submit();
    }
  };

  return (
    <form onSubmit={submit} className="border-t border-border-subtle bg-surface p-3 sm:p-4">
      <div className="flex items-end gap-2 rounded-2xl border border-border-subtle bg-surface-raised p-2 shadow-sm focus-within:border-brand-500 focus-within:ring-2 focus-within:ring-brand-500/20">
        <label htmlFor="assistant-question" className="sr-only">
          Ask the assistant
        </label>
        <textarea
          id="assistant-question"
          ref={textareaRef}
          rows={1}
          value={value}
          onChange={(event) => setValue(event.target.value)}
          onKeyDown={onKeyDown}
          placeholder="Ask about products, stock, orders or sales…"
          aria-describedby="assistant-question-hint"
          className="max-h-[200px] min-h-10 flex-1 resize-none bg-transparent px-2 py-2 text-sm text-content placeholder:text-content-muted focus:outline-none"
        />
        <button
          type="submit"
          disabled={!canSend}
          aria-label="Send question"
          className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-brand-600 text-white transition-colors hover:bg-brand-700 disabled:cursor-not-allowed disabled:bg-brand-300"
        >
          <SendHorizontal className="size-4" aria-hidden="true" />
        </button>
      </div>
      <p id="assistant-question-hint" className="mt-1.5 flex justify-between px-2 text-xs text-content-muted">
        <span>Enter to send, Shift+Enter for a new line</span>
        <span className={cn(value.length > MAX_QUESTION_LENGTH && 'font-medium text-danger')}>
          {value.length}/{MAX_QUESTION_LENGTH}
        </span>
      </p>
    </form>
  );
};
