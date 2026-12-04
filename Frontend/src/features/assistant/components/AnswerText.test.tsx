import { describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import { AnswerText, parseAnswer } from './AnswerText';

describe('AnswerText', () => {
  it('turns dash, star and numbered lines into one list', () => {
    expect(parseAnswer('Low stock:\n- Kettle (2)\n* Toaster (0)\n3. Mug (1)')).toEqual([
      { kind: 'paragraph', lines: ['Low stock:'] },
      { kind: 'list', items: ['Kettle (2)', 'Toaster (0)', 'Mug (1)'] },
    ]);
  });

  it('splits paragraphs on blank lines and drops Markdown heading marks', () => {
    expect(parseAnswer('## Summary\nRevenue is up.\n\nOrders are steady.')).toEqual([
      { kind: 'paragraph', lines: ['Summary', 'Revenue is up.'] },
      { kind: 'paragraph', lines: ['Orders are steady.'] },
    ]);
  });

  it('renders bold and never interprets the answer as HTML', () => {
    render(<AnswerText text={'Total: **$1,250.00**\n<img src=x onerror=alert(1)>'} />);

    expect(screen.getByText('$1,250.00').tagName).toBe('STRONG');
    expect(screen.getByText('<img src=x onerror=alert(1)>')).toBeInTheDocument();
    expect(document.querySelector('img')).toBeNull();
  });
});
