import type { IsoDate } from './model.ts'

/**
 * The day the prototype pretends it is, so that open items, deadlines and the running quarter
 * stay the same in every walk-through; the fictitious data are seen from this day. Everything
 * that needs "today" takes it from here. In stage 1 the server's clock decides.
 */
export const heute: IsoDate = '2026-11-29'
