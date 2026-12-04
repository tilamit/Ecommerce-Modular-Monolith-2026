import type { ReactNode } from 'react';

/**
 * Renders an answer as paragraphs and bullet lists.
 *
 * The model is asked for plain text with "- " bullets, but models drift into Markdown, so
 * `**bold**` and `*`/`•` bullets are understood too. Everything is rendered as text nodes;
 * nothing the model writes is ever treated as HTML.
 */
type Block = { kind: 'paragraph'; lines: string[] } | { kind: 'list'; items: string[] };

const BULLET = /^\s*(?:[-*•]|\d+[.)])\s+/;

export const parseAnswer = (text: string): Block[] => {
  const blocks: Block[] = [];

  for (const rawLine of text.replace(/\r\n/g, '\n').split('\n')) {
    const line = rawLine.trimEnd();
    const last = blocks.at(-1);

    if (line.trim() === '') {
      // A blank line closes the current block.
      blocks.push({ kind: 'paragraph', lines: [] });
      continue;
    }

    if (BULLET.test(line)) {
      const item = line.replace(BULLET, '');

      if (last?.kind === 'list') {
        last.items.push(item);
      } else {
        blocks.push({ kind: 'list', items: [item] });
      }

      continue;
    }

    if (last?.kind === 'paragraph') {
      last.lines.push(line.replace(/^#+\s*/, ''));
    } else {
      blocks.push({ kind: 'paragraph', lines: [line.replace(/^#+\s*/, '')] });
    }
  }

  return blocks.filter((block) => (block.kind === 'list' ? block.items.length > 0 : block.lines.length > 0));
};

/** `**bold**` to <strong>; every other character stays literal text. */
const inline = (text: string): ReactNode[] =>
  text.split(/(\*\*[^*]+\*\*)/g).map((part, index) =>
    part.startsWith('**') && part.endsWith('**') && part.length > 4 ? (
      <strong key={index} className="font-semibold">
        {part.slice(2, -2)}
      </strong>
    ) : (
      part
    ),
  );

export const AnswerText = ({ text }: { text: string }) => (
  <div className="space-y-2 break-words">
    {parseAnswer(text).map((block, index) =>
      block.kind === 'list' ? (
        <ul key={index} className="list-disc space-y-1 pl-5 marker:text-content-muted">
          {block.items.map((item, itemIndex) => (
            <li key={itemIndex}>{inline(item)}</li>
          ))}
        </ul>
      ) : (
        <p key={index}>
          {block.lines.map((line, lineIndex) => (
            <span key={lineIndex}>
              {lineIndex > 0 && <br />}
              {inline(line)}
            </span>
          ))}
        </p>
      ),
    )}
  </div>
);
