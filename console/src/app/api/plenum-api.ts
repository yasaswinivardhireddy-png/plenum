import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Controller, Gateway, NewZone, Session, Zone } from './models';

const API = '/api/v1';

// Without a limit, a request that never gets an answer would stop the polling and block the bulk assignment.
const options = { timeout: 15_000 };

@Injectable({ providedIn: 'root' })
export class PlenumApi {
  private readonly http = inject(HttpClient);

  signIn(email: string, password: string) {
    return this.http.post<Session>(`${API}/auth/token`, { email, password }, options);
  }

  getGateways() {
    return this.http.get<Gateway[]>(`${API}/gateways`, options);
  }

  getControllers() {
    return this.http.get<Controller[]>(`${API}/controllers`, options);
  }

  createZone(zone: NewZone) {
    return this.http.post<Zone>(`${API}/zones`, zone, options);
  }

  updateZone(id: number, change: { name: string; floor: string }) {
    return this.http.patch<Zone>(`${API}/zones/${id}`, change, options);
  }

  deleteZone(id: number) {
    return this.http.delete<void>(`${API}/zones/${id}`, options);
  }
}
