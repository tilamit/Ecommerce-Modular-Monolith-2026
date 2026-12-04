import { AlertCircle, Bot, RotateCcw, UserRound } from 'lucide-react';
import { cn } from '../../../shared/lib/cn';
import { Button } from '../../../shared/components/ui/Button';
import type { ChatEntry } from '../assistantStore';
import { AnswerText } from './AnswerText';

/** Tool names as an administrator would say them. */
const TOOL_LABELS: Record<string, string> = {
  get_store_overview: 'Store overview',
  search_products: 'Products',
  get_low_stock_products: 'Inventory stock',
  list_categories: 'Categories',
  get_order_details: 'Order details',
  get_recent_orders: 'Recent orders',
  get_sales_summary: 'Sales',
  find_customer: 'Customer',
  get_top_customers: 'Top customers',
  get_customer_purchase_details: 'Customer purchases',
  get_customer_segments: 'Customer segments',
  get_guest_order_summary: 'Guest orders',
  get_product_sales: 'Product sales',
  get_sales_by_category: 'Sales by category',
  get_top_products_by_category: 'Top products by category',
  get_top_products_by_category_registered: 'Top products by category (customers)',
  get_top_products_by_category_guests: 'Top products by category (guests)',
  compare_category_purchases: 'Customers vs guests by category',
  get_order_status_breakdown: 'Order statuses',
};

export const toolLabel = (name: string) => TOOL_LABELS[name] ?? name.replace(/_/g, ' ');

const timeOf = (iso: string) =>
  new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });

interface ChatBubbleProps {
  entry: ChatEntry;
  onRetry?: () => void;
}

export const ChatBubble = ({ entry, onRetry }: ChatBubbleProps) => {
  const isUser = entry.role === 'user';
  const sources = [...new Set((entry.toolsUsed ?? []).filter((t) => t.succeeded).map((t) => toolLabel(t.name)))];

  return (
    <li className={cn('flex gap-3', isUser && 'flex-row-reverse')}>
      <span
        className={cn(
          'mt-1 flex size-8 shrink-0 items-center justify-center rounded-full',
          isUser ? 'bg-brand-500/15 text-brand-600' : 'bg-brand-600 text-white',
          entry.isError && 'bg-danger/15 text-danger',
        )}
        aria-hidden="true"
      >
        {isUser ? <UserRound className="size-4" /> : entry.isError ? <AlertCircle className="size-4" /> : <Bot className="size-4" />}
      </span>

      <div className={cn('flex max-w-[85%] flex-col gap-1 sm:max-w-[75%]', isUser && 'items-end')}>
        <span className="sr-only">{isUser ? 'You said' : 'Assistant said'}</span>
        <div
          className={cn(
            'rounded-2xl px-4 py-2.5 text-sm leading-relaxed shadow-sm',
            isUser
              ? 'rounded-tr-sm bg-brand-600 text-white'
              : 'rounded-tl-sm border border-border-subtle bg-surface-raised text-content',
            entry.isError && 'border-danger/40 bg-danger/5',
          )}
        >
          {isUser ? <p className="whitespace-pre-wrap break-words">{entry.content}</p> : <AnswerText text={entry.content} />}

          {entry.isError && onRetry && (
            <Button
              variant="secondary"
              size="sm"
              className="mt-3"
              leadingIcon={<RotateCcw className="size-3.5" aria-hidden="true" />}
              onClick={onRetry}
            >
              Try again
            </Button>
          )}
        </div>

        <div className={cn('flex flex-wrap items-center gap-1.5 px-1 text-xs text-content-muted', isUser && 'justify-end')}>
          <time dateTime={entry.createdAt}>{timeOf(entry.createdAt)}</time>
          {entry.elapsedMs !== undefined && <span>· {(entry.elapsedMs / 1000).toFixed(1)}s</span>}
          {sources.length > 0 && (
            <>
              <span>· from</span>
              {sources.map((source) => (
                <span key={source} className="rounded-full bg-surface-sunken px-2 py-0.5 text-content-muted">
                  {source}
                </span>
              ))}
            </>
          )}
        </div>
      </div>
    </li>
  );
};

/** Shown while an answer is on its way. The text is for screen readers; the dots are decoration. */
export const ThinkingBubble = () => (
  <li className="flex gap-3">
    <span className="mt-1 flex size-8 shrink-0 items-center justify-center rounded-full bg-brand-600 text-white" aria-hidden="true">
      <Bot className="size-4" />
    </span>
    <div className="flex items-center gap-1.5 rounded-2xl rounded-tl-sm border border-border-subtle bg-surface-raised px-4 py-3.5 shadow-sm">
      <span className="sr-only">The assistant is looking that up</span>
      {[0, 150, 300].map((delay) => (
        <span
          key={delay}
          className="size-2 animate-bounce rounded-full bg-content-muted motion-reduce:animate-none"
          style={{ animationDelay: `${delay}ms` }}
          aria-hidden="true"
        />
      ))}
    </div>
  </li>
);
