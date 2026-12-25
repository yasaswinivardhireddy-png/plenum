// The same limits as in the API, checked here first so that the user gets an answer while typing.
export const LOWEST = 16;
export const HIGHEST = 30;
export const STEP = 0.5;
export const SMALLEST_GAP = 1;

/** What is in the form. Numbers stay text until they are sent, so that half-typed values are possible. */
export interface SetpointForm {
  heat: string;
  cool: string;
  reason: string;
}

export type SetpointProblems = Partial<Record<keyof SetpointForm, string>>;

function temperatureProblem(text: string) {
  const value = Number(text);
  if (text.trim() === '' || !(value >= LOWEST && value <= HIGHEST)) {
    return `Enter a temperature from ${LOWEST} to ${HIGHEST} °C.`;
  }
  if (!Number.isInteger(value / STEP)) return `Use steps of ${STEP} °C, for example 21.5.`;
}

export function checkSetpoint({ heat, cool, reason }: SetpointForm): SetpointProblems {
  const problems: SetpointProblems = {};

  const heatProblem = temperatureProblem(heat);
  if (heatProblem) problems.heat = heatProblem;

  const coolProblem = temperatureProblem(cool);
  if (coolProblem) problems.cool = coolProblem;
  else if (!heatProblem && Number(cool) - Number(heat) < SMALLEST_GAP) {
    problems.cool = `Cooling must start at least ${SMALLEST_GAP} °C above heating.`;
  }

  if (reason.trim() === '') problems.reason = 'Enter a reason. It is stored with the change.';
  return problems;
}
