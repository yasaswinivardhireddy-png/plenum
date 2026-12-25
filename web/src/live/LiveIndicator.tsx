import { useAppSelector } from '../app/hooks';
import { selectConnection, type ConnectionStatus } from '../app/uiSlice';
import './LiveIndicator.scss';

const texts: Record<ConnectionStatus, string> = {
  connecting: 'Connecting',
  live: 'Live',
  reconnecting: 'Reconnecting',
};

export function LiveIndicator() {
  const connection = useAppSelector(selectConnection);
  return (
    <p className={`live-indicator live-indicator--${connection}`} role="status">
      <span className="live-indicator__dot" aria-hidden="true" />
      {texts[connection]}
      {connection === 'reconnecting' && (
        <span className="live-indicator__hint"> Values refresh every 10 seconds.</span>
      )}
    </p>
  );
}
