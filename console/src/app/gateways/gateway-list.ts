import { DatePipe } from '@angular/common';
import { Component, inject } from '@angular/core';
import { Store } from '@ngrx/store';
import { gatewaysFeature } from './gateways.reducer';

@Component({
  selector: 'app-gateway-list',
  imports: [DatePipe],
  templateUrl: './gateway-list.html',
})
export class GatewayList {
  protected readonly gateways = inject(Store).selectSignal(gatewaysFeature.selectGateways);
}
