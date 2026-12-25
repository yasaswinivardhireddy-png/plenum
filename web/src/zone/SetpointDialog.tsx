import { useEffect, useId, useRef, useState, type InputHTMLAttributes, type SubmitEvent } from 'react';
import { useChangeSetpointMutation } from '../api/api';
import type { Zone } from '../api/types';
import { ActionButton } from '../shared/ActionButton';
import { ComfortBar } from '../shared/ComfortBar';
import { ErrorNotice } from '../shared/ErrorNotice';
import { formatRange, formatTemperature } from '../shared/format';
import { zoneState } from '../shared/zoneState';
import { checkSetpoint, HIGHEST, LOWEST, SMALLEST_GAP, STEP, type SetpointForm } from './setpointRules';
import './SetpointDialog.scss';

/** The start value of a field. A setpoint can be an average like 21.3, but the form works in steps. */
const toStep = (value?: number) => (value === undefined ? '' : String(Math.round(value / STEP) * STEP));

export function SetpointDialog({ zone, onClose }: { zone: Zone; onClose: () => void }) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const [form, setForm] = useState<SetpointForm>(() => ({
    heat: toStep(zone.latest?.heatSetpoint),
    cool: toStep(zone.latest?.coolSetpoint),
    reason: '',
  }));
  const [showProblems, setShowProblems] = useState(false);
  const [send, { data: confirmed, error, isLoading, originalArgs, reset }] = useChangeSetpointMutation();

  useEffect(() => dialogRef.current?.showModal(), []);

  const problems = checkSetpoint(form);
  const firstProblem = Object.keys(problems)[0];

  function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault();
    if (isLoading) return;
    if (error && originalArgs) {
      void send(originalArgs); // A retry: the same change with the same Idempotency-Key.
      return;
    }
    setShowProblems(true);
    if (firstProblem) {
      event.currentTarget.querySelector<HTMLInputElement>(`[name=${firstProblem}]`)?.focus();
      return;
    }
    void send({
      zoneId: zone.id,
      heatSetpoint: Number(form.heat),
      coolSetpoint: Number(form.cool),
      reason: form.reason.trim(),
      idempotencyKey: crypto.randomUUID(),
    });
  }

  const field = (name: keyof SetpointForm) => ({
    name,
    value: form[name],
    problem: showProblems ? problems[name] : undefined,
    readOnly: isLoading,
    onChange: (event: { target: HTMLInputElement }) => {
      setForm({ ...form, [name]: event.target.value });
      reset(); // After an edit it is a new change, not a retry.
    },
  });
  const temperature = { type: 'number', min: LOWEST, max: HIGHEST, step: STEP };
  const { latest } = zone;

  return (
    <dialog
      ref={dialogRef}
      className="setpoint-dialog"
      aria-labelledby="setpoint-title"
      // A change that is on its way cannot be cancelled, so Escape must not look as if it did that.
      closedby={isLoading ? 'none' : 'closerequest'}
      onClose={onClose}
    >
      <form onSubmit={handleSubmit} noValidate>
        <h2 id="setpoint-title">Change setpoint</h2>
        <p className="setpoint-dialog__zone">
          {zone.name}
          {latest && `, now ${formatTemperature(latest.zoneTemp)}`}
        </p>

        {!confirmed && (
          <>
            <div className="setpoint-dialog__range" role="group" aria-label="Setpoint range" aria-describedby="setpoint-hint">
              <Field label="Heating (°C)" {...temperature} {...field('heat')} />
              <Field label="Cooling (°C)" {...temperature} {...field('cool')} />
            </div>
            {latest && !problems.heat && !problems.cool && (
              <ComfortBar
                point={{ zoneTemp: latest.zoneTemp, heatSetpoint: Number(form.heat), coolSetpoint: Number(form.cool) }}
                state={zoneState(zone)}
              />
            )}
            <p id="setpoint-hint" className="setpoint-dialog__hint">
              From {LOWEST} to {HIGHEST} °C. Cooling must be at least {SMALLEST_GAP} °C above heating.
            </p>
            <Field label="Reason" type="text" autoComplete="off" {...field('reason')} />
          </>
        )}

        <div className="setpoint-dialog__status" role="status">
          {isLoading && (
            <>
              <span className="spinner-border spinner-border-sm" aria-hidden="true" />
              Sent. Waiting for the controller to confirm…
            </>
          )}
          {confirmed && (
            <>
              <strong>Confirmed by the controller in {confirmed.roundTripMs} ms</strong>
              <span>The setpoint range is now {formatRange(confirmed.heatSetpoint, confirmed.coolSetpoint)}.</span>
            </>
          )}
        </div>
        {error && <ErrorNotice error={error} />}

        <div className="setpoint-dialog__buttons">
          {confirmed ? (
            // Without the key, React would turn the Cancel button into this one, and autoFocus would do nothing.
            <button
              key="close"
              type="button"
              className="btn btn-primary"
              autoFocus
              onClick={() => dialogRef.current?.close()}
            >
              Close
            </button>
          ) : (
            <>
              <button
                type="button"
                className="btn btn-outline-secondary"
                disabled={isLoading}
                onClick={() => dialogRef.current?.close()}
              >
                Cancel
              </button>
              <ActionButton type="submit" className="btn btn-primary" busyText={isLoading && 'Sending…'}>
                {error ? 'Retry' : 'Change setpoint'}
              </ActionButton>
            </>
          )}
        </div>
      </form>
    </dialog>
  );
}

interface FieldProps extends InputHTMLAttributes<HTMLInputElement> {
  label: string;
  problem?: string;
}

function Field({ label, problem, ...input }: FieldProps) {
  const id = useId();
  return (
    <div>
      <label className="form-label" htmlFor={id}>
        {label}
      </label>
      <input
        id={id}
        className={`form-control ${problem ? 'is-invalid' : ''}`}
        required
        aria-invalid={Boolean(problem)}
        aria-describedby={problem ? `${id}-problem` : undefined}
        {...input}
      />
      {problem && (
        <p id={`${id}-problem`} className="invalid-feedback">
          {problem}
        </p>
      )}
    </div>
  );
}
