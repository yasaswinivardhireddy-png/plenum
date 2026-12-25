import { SessionActions } from '../session/session.actions';
import { controller, row, threeControllers } from '../testing/test-data';
import { ControllersApiActions, ControllersPageActions } from './controllers.actions';
import { ControllersState, controllersFeature } from './controllers.reducer';

const { reducer } = controllersFeature;
type Action = Parameters<typeof reducer>[1];

/** Runs the actions one after the other, starting with an empty list. */
const run = (...actions: Action[]) => actions.reduce<ControllersState | undefined>(reducer, undefined)!;

const loaded = ControllersApiActions.loadSucceeded({ controllers: threeControllers });
const [first, second, third] = threeControllers.map((data) => row(data));
const assignFirst = ControllersPageActions.assignSubmitted({ controller: first, zoneName: 'Room 1', floor: '2' });

describe('controllers reducer', () => {
  describe('assign', () => {
    it('shows the new zone before the API has answered', () => {
      const state = run(loaded, assignFirst);

      expect(state.entities[first.id]).toMatchObject({ zoneId: null, zoneName: 'Room 1', floor: '2' });
      expect(state.entities[first.id]?.rollback).toEqual({ zoneId: null, zoneName: null, floor: null });
    });

    it('takes over the zone from the answer', () => {
      const zone = { id: 7, name: 'Room 1', floor: '2' };
      const state = run(loaded, assignFirst, ControllersApiActions.saveSucceeded({ controllerId: first.id, zone }));

      expect(state.entities[first.id]).toMatchObject({ zoneId: 7, zoneName: 'Room 1', floor: '2', rollback: null });
      expect(state.lastSaved?.name).toBe('VAV-1');
    });

    it('goes back to unassigned when the save fails, and keeps the message and the input', () => {
      const state = run(
        loaded,
        assignFirst,
        ControllersApiActions.saveFailed({ controllerId: first.id, message: 'Someone else assigned this controller.' }),
      );

      expect(state.entities[first.id]).toMatchObject({ zoneName: null, floor: null, rollback: null });
      expect(state.entities[first.id]?.failed).toEqual({
        message: 'Someone else assigned this controller.',
        zoneName: 'Room 1',
        floor: '2',
      });
    });

    it('removes the old message when the user tries again', () => {
      const failed = ControllersApiActions.saveFailed({ controllerId: first.id, message: 'The name is too long.' });

      expect(run(loaded, assignFirst, failed, assignFirst).entities[first.id]?.failed).toBeNull();
    });
  });

  describe('new data while a save is running', () => {
    it('keeps the unsaved change on the screen', () => {
      const newFirmware = threeControllers.map((data) => ({ ...data, firmware: '5.0' }));
      const state = run(loaded, assignFirst, ControllersApiActions.loadSucceeded({ controllers: newFirmware }));

      expect(state.entities[first.id]).toMatchObject({ zoneName: 'Room 1', firmware: '5.0' });
    });

    it('goes back to the new data, not to the old data, when the save fails', () => {
      const takenByOthers = [{ ...threeControllers[0], zoneId: 9, zoneName: 'Lab', floor: '3' }];
      const state = run(
        loaded,
        assignFirst,
        ControllersApiActions.loadSucceeded({ controllers: takenByOthers }),
        ControllersApiActions.saveFailed({ controllerId: first.id, message: 'Conflict' }),
      );

      expect(state.entities[first.id]).toMatchObject({ zoneId: 9, zoneName: 'Lab', floor: '3' });
    });
  });

  describe('rename and unassign', () => {
    const assigned = controller({ zoneId: 7, zoneName: 'Room 1', floor: '2' });
    const loadedAssigned = ControllersApiActions.loadSucceeded({ controllers: [assigned] });
    const saveFailed = ControllersApiActions.saveFailed({ controllerId: first.id, message: 'No connection' });

    it('shows the new name at once and goes back to the old name when the save fails', () => {
      const rename = ControllersPageActions.renameSubmitted({
        controller: row(assigned),
        zoneId: 7,
        zoneName: 'Office',
        floor: '2',
      });

      expect(run(loadedAssigned, rename).entities[first.id]?.zoneName).toBe('Office');
      expect(run(loadedAssigned, rename, saveFailed).entities[first.id]).toMatchObject(assigned);
    });

    it('shows the controller as unassigned at once and gives the zone back when the save fails', () => {
      const unassign = ControllersPageActions.unassignConfirmed({ controller: row(assigned), zoneId: 7 });

      expect(run(loadedAssigned, unassign).entities[first.id]?.zoneName).toBeNull();
      expect(run(loadedAssigned, unassign, saveFailed).entities[first.id]).toMatchObject(assigned);
    });
  });

  describe('bulk assignment', () => {
    const drafts = [first, second, third].map((item, index) => ({
      controller: item,
      zoneName: `Room ${index + 1}`,
      floor: '2',
    }));
    const submitted = ControllersPageActions.bulkAssignSubmitted({ drafts });
    const firstSaved = ControllersApiActions.bulkSaveSucceeded({
      controllerId: first.id,
      zone: { id: 1, name: 'Room 1', floor: '2' },
    });
    const secondFailed = ControllersApiActions.bulkSaveFailed({ controllerId: second.id, message: 'Conflict' });

    it('shows all new zones at once and undoes only the one that fails', () => {
      const state = run(loaded, submitted, firstSaved, secondFailed);

      expect([first, second, third].map(({ id }) => state.entities[id]?.zoneName)).toEqual(['Room 1', null, 'Room 3']);
      expect(state.bulk.map(({ status }) => status)).toEqual(['saved', 'failed', 'waiting']);
      expect(state.bulk[1].message).toBe('Conflict');
    });

    it('tries only the failed controllers again', () => {
      const thirdSaved = ControllersApiActions.bulkSaveSucceeded({
        controllerId: third.id,
        zone: { id: 3, name: 'Room 3', floor: '2' },
      });
      const state = run(
        loaded,
        submitted,
        firstSaved,
        secondFailed,
        thirdSaved,
        ControllersPageActions.bulkRetryClicked(),
      );

      expect(state.bulk.map(({ status }) => status)).toEqual(['saved', 'waiting', 'saved']);
      expect(state.entities[second.id]?.zoneName).toBe('Room 2');
    });

    it('no longer lists a failure when the user has assigned the controller with its own button', () => {
      const state = run(
        loaded,
        submitted,
        secondFailed,
        ControllersPageActions.assignSubmitted({ controller: second, zoneName: 'Office', floor: '2' }),
        ControllersApiActions.saveSucceeded({ controllerId: second.id, zone: { id: 2, name: 'Office', floor: '2' } }),
      );

      expect(state.bulk[1].status).toBe('saved');
    });

    it('still lists a failure when the user has only removed the zone of someone else', () => {
      const state = run(
        loaded,
        submitted,
        secondFailed,
        ControllersApiActions.saveSucceeded({ controllerId: second.id, zone: null }),
      );

      expect(state.bulk[1].status).toBe('failed');
    });
  });

  it('removes a controller from the selection when someone else has assigned it', () => {
    const select = ControllersPageActions.selectionChanged({ controllerIds: [first.id, second.id], selected: true });
    const firstTaken = [{ ...threeControllers[0], zoneId: 9, zoneName: 'Lab', floor: '3' }, threeControllers[1]];
    const state = run(loaded, select, ControllersApiActions.loadSucceeded({ controllers: firstTaken }));

    expect(state.entities[first.id]?.selected).toBe(false);
    expect(state.entities[second.id]?.selected).toBe(true);
  });

  it('keeps the list when a reload fails, and removes the message after the next good answer', () => {
    const failed = run(loaded, ControllersApiActions.loadFailed({ message: 'No connection' }));
    expect(failed.ids).toHaveLength(3);
    expect(failed.error).toBe('No connection');

    expect(reducer(failed, loaded).error).toBeNull();
  });

  it('forgets everything on sign-out, because the next user can belong to another customer', () => {
    expect(run(loaded, assignFirst, SessionActions.signedOut({ expired: false }))).toEqual(
      run(SessionActions.signedOut({ expired: false })),
    );
  });
});
