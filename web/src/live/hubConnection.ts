import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { readToken } from '../session/sessionStore';

export function createHubConnection() {
  return new HubConnectionBuilder()
    .withUrl('/hubs/live', { accessTokenFactory: () => readToken() ?? '' })
    .configureLogging(LogLevel.Warning)
    .build();
}
