import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import axe from 'axe-core';
import { AssistantPage } from './AssistantPage';
import { askAssistant, fetchAssistantStatus } from '../api';
import { useAssistantStore } from '../assistantStore';
import { useAuthStore } from '../../../shared/api/authStore';
import { ApiError } from '../../../shared/api/httpClient';
import type { UserProfile } from '../../../shared/api/types';

vi.mock('../api', () => ({ askAssistant: vi.fn(), fetchAssistantStatus: vi.fn() }));

beforeAll(() => {
  // jsdom lays nothing out, so scrolling the transcript is a no-op stub.
  Element.prototype.scrollTo = vi.fn();
});

const renderPage = () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });

  return render(
    <QueryClientProvider client={client}>
      <AssistantPage />
    </QueryClientProvider>,
  );
};

const answer = (text: string) => ({
  answer: text,
  toolsUsed: [{ name: 'get_low_stock_products', succeeded: true }],
  model: 'openai/gpt-oss-120b',
  elapsedMs: 1800,
});

describe('AssistantPage', () => {
  beforeEach(() => {
    vi.mocked(askAssistant).mockReset();
    vi.mocked(fetchAssistantStatus).mockResolvedValue({
      configured: true,
      model: 'openai/gpt-oss-120b',
      tools: ['get_low_stock_products', 'get_recent_orders'],
    });
    useAssistantStore.setState({ ownerId: null, entries: [] });
    useAuthStore.setState({ user: { id: 'admin-1', firstName: 'Site', permissions: [] } as unknown as UserProfile });
  });

  it('greets the user and offers suggestions before the first question', async () => {
    renderPage();

    expect(screen.getByRole('heading', { name: 'Hi Site, what would you like to know?' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Which products are running low on stock?' })).toBeInTheDocument();
    expect(await screen.findByText(/Can look up: Inventory stock, Recent orders/)).toBeInTheDocument();
  });

  it('shows the question and the answer, with where the answer came from', async () => {
    vi.mocked(askAssistant).mockResolvedValue(answer('- Kettle: 2 left'));
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText('Ask the assistant'), 'What is low on stock?{Enter}');

    expect(await screen.findByText('Kettle: 2 left')).toBeInTheDocument();
    expect(screen.getByText('What is low on stock?')).toBeInTheDocument();
    expect(screen.getByText('Inventory stock')).toBeInTheDocument();
    expect(askAssistant).toHaveBeenCalledWith('What is low on stock?', [], expect.any(AbortSignal));
  });

  it('sends the earlier turns with a follow-up question', async () => {
    vi.mocked(askAssistant)
      .mockResolvedValueOnce(answer('Kettle: 2 left'))
      .mockResolvedValueOnce(answer('It costs $25.00'));
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText('Ask the assistant'), 'What is low on stock?{Enter}');
    await screen.findByText('Kettle: 2 left');
    await user.type(screen.getByLabelText('Ask the assistant'), 'How much is it?{Enter}');
    await screen.findByText('It costs $25.00');

    expect(askAssistant).toHaveBeenLastCalledWith(
      'How much is it?',
      [
        { role: 'user', content: 'What is low on stock?' },
        { role: 'assistant', content: 'Kettle: 2 left' },
      ],
      expect.any(AbortSignal),
    );
  });

  it('explains a failure by its code and asks again without repeating the question', async () => {
    vi.mocked(askAssistant)
      .mockRejectedValueOnce(new ApiError(504, { status: 504, code: 'assistant_timeout', title: 'Timeout' }))
      .mockResolvedValueOnce(answer('Found it'));
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText('Ask the assistant'), 'Revenue this year?{Enter}');

    expect(await screen.findByText(/took too long to answer/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(await screen.findByText('Found it')).toBeInTheDocument();
    expect(screen.queryByText(/took too long to answer/)).not.toBeInTheDocument();
    expect(screen.getAllByText('Revenue this year?')).toHaveLength(1);
  });

  it('starts a new chat', async () => {
    vi.mocked(askAssistant).mockResolvedValue(answer('Done'));
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole('button', { name: 'Who are our most frequent buyers?' }));
    await screen.findByText('Done');
    await user.click(screen.getByRole('button', { name: 'New chat' }));

    expect(screen.queryByText('Done')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { name: /what would you like to know/ })).toBeInTheDocument();
  });

  it('warns when the server has no model configured', async () => {
    vi.mocked(fetchAssistantStatus).mockResolvedValue({ configured: false, model: 'm', tools: [] });
    renderPage();

    expect(await screen.findByRole('alert')).toHaveTextContent(/no model API key/);
    expect(screen.getByRole('button', { name: 'Send question' })).toBeDisabled();
  });

  it('has no detectable accessibility violations', async () => {
    vi.mocked(askAssistant).mockResolvedValue(answer('- Kettle: 2 left'));
    const user = userEvent.setup();
    const { container } = renderPage();

    await user.type(screen.getByLabelText('Ask the assistant'), 'Stock?{Enter}');
    await screen.findByText('Kettle: 2 left');

    const results = await axe.run(container, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.map((v) => `${v.id}: ${v.help}`)).toEqual([]);
  });

  it('keeps the send button disabled for an empty question', async () => {
    renderPage();

    await waitFor(() => expect(screen.getByRole('button', { name: 'Send question' })).toBeDisabled());
  });
});
