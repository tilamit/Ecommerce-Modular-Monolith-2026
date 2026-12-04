/** The assistant's public surface. Only the router needs it, and it imports the page lazily. */
export { fetchAssistantStatus, askAssistant } from './api';
export type { AssistantAnswer, AssistantStatus, AssistantTurn } from './api';
