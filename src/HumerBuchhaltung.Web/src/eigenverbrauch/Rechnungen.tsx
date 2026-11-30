import { zodResolver } from "@hookform/resolvers/zod";
import { useState } from "react";
import { Controller, useForm, type UseFormReturn } from "react-hook-form";
import { z } from "zod";
import { ApiError } from "../api/client.ts";
import {
  useRechnungLoeschen,
  useRechnungSpeichern,
  type EigenverbrauchJahr,
  type Rechnung,
} from "../api/eigenverbrauch.ts";
import { errorText } from "../api/queries.ts";
import { Button } from "../ui/Button.tsx";
import { Dialog, DialogActions } from "../ui/Dialog.tsx";
import { Notice } from "../ui/Feedback.tsx";
import { DateField, MoneyField, SelectField, TextField } from "../ui/Field.tsx";
import { formatDate, formatEuro } from "../ui/format.ts";
import { Amount, Card, RowTitle } from "../ui/Layout.tsx";
import { DataTable, type Column } from "../ui/Table.tsx";
import { useToast } from "../ui/Toast.tsx";
import { formatCent, formatKwh, naechsterTag, parseKwh } from "./texte.ts";

const schema = z.object({
  von: z.string().min(1, "Bitte den ersten Tag der Rechnung angeben."),
  bis: z.string().min(1, "Bitte den letzten Tag der Rechnung angeben."),
  lieferantId: z.string().min(1, "Bitte den Stromlieferanten wählen."),
  kwh: z
    .string()
    .refine(
      (value) => (parseKwh(value) ?? 0) > 0,
      "Bitte die gekauften kWh angeben, zum Beispiel 1.120.",
    ),
  energiekostenNetto: z
    .number({ message: "Bitte die Energiekosten netto in Euro angeben." })
    .min(0, "Die Energiekosten können nicht negativ sein."),
  note: z.string(),
});

type Werte = z.infer<typeof schema>;

const felder = [
  "von",
  "bis",
  "lieferantId",
  "kwh",
  "energiekostenNetto",
  "note",
] as const;

function eingabe(werte: Werte) {
  return {
    von: werte.von,
    bis: werte.bis,
    lieferantId: werte.lieferantId,
    kwh: parseKwh(werte.kwh),
    energiekostenNetto: werte.energiekostenNetto,
    note: werte.note.trim() || null,
  };
}

/** The answer of the server at the fields it concerns; anything else as one sentence. */
function serverFehler(
  error: unknown,
  form: UseFormReturn<Werte>,
  setFehler: (text: string | null) => void,
  fallback: string,
) {
  const zugeordnet = Object.entries(
    error instanceof ApiError ? error.fieldErrors : {},
  ).filter(([name]) => (felder as readonly string[]).includes(name));
  zugeordnet.forEach(([name, messages]) =>
    form.setError(name as keyof Werte, { message: messages.join(" ") }),
  );
  if (zugeordnet.length === 0) setFehler(errorText(error, fallback));
}

function Felder({
  form,
  daten,
  kompakt,
}: {
  form: UseFormReturn<Werte>;
  daten: EigenverbrauchJahr;
  kompakt?: boolean;
}) {
  const {
    register,
    control,
    formState: { errors },
  } = form;
  return (
    <div
      className={
        kompakt
          ? "grid gap-4 sm:grid-cols-2 lg:grid-cols-[repeat(2,minmax(0,9rem))_minmax(0,1fr)_repeat(2,minmax(0,9rem))]"
          : "grid gap-4 sm:grid-cols-2"
      }
    >
      <DateField label="Von" error={errors.von?.message} {...register("von")} />
      <DateField label="Bis" error={errors.bis?.message} {...register("bis")} />
      <SelectField
        label="Stromlieferant"
        error={errors.lieferantId?.message}
        {...register("lieferantId")}
      >
        <option value="">Bitte wählen</option>
        {daten.geschaeftspartner.map((partner) => (
          <option key={partner.id} value={partner.id}>
            {partner.name}
          </option>
        ))}
      </SelectField>
      <TextField
        label="Gekauft"
        hint={kompakt ? undefined : "In kWh."}
        inputMode="decimal"
        autoComplete="off"
        className="text-right tabular-nums"
        error={errors.kwh?.message}
        {...register("kwh")}
      />
      <Controller
        control={control}
        name="energiekostenNetto"
        render={({ field }) => (
          <MoneyField
            label="Energiekosten netto"
            hint={
              kompakt
                ? undefined
                : "Nur der Energiepreis, ohne Grundpreis, Netz und Abgaben."
            }
            allowNegative={false}
            error={errors.energiekostenNetto?.message}
            name={field.name}
            ref={field.ref}
            value={Number.isFinite(field.value) ? field.value : null}
            onValueChange={(value) => field.onChange(value ?? Number.NaN)}
            onBlur={field.onBlur}
          />
        )}
      />
    </div>
  );
}

/**
 * Entering a year's invoices one after the other: Enter saves, and the next line is ready – it starts
 * the day after the last one ended, with the same supplier, and the focus is on its last day.
 */
export function RechnungErfassen({
  mandantId,
  standortId,
  daten,
}: {
  mandantId: string;
  standortId: string | undefined;
  daten: EigenverbrauchJahr;
}) {
  const speichern = useRechnungSpeichern(mandantId, standortId);
  const loeschen = useRechnungLoeschen(mandantId, standortId);
  const toast = useToast();
  const [fehler, setFehler] = useState<string | null>(null);
  const letzte = daten.berechnung.rechnungen.at(-1);
  const form = useForm<Werte>({
    resolver: zodResolver(schema),
    defaultValues: {
      von: letzte ? naechsterTag(letzte.bis) : `${daten.jahr}-01-01`,
      bis: "",
      lieferantId: letzte?.lieferantId ?? "",
      kwh: "",
      energiekostenNetto: Number.NaN,
      note: "",
    },
  });
  const {
    handleSubmit,
    reset,
    setFocus,
    formState: { isSubmitting },
  } = form;

  const absenden = handleSubmit(async (werte) => {
    setFehler(null);
    try {
      const jahr = await speichern.mutateAsync({
        ziel: {
          jahr: daten.jahr,
          standortId: daten.standortId,
          version: daten.version,
        },
        eingabe: eingabe(werte),
      });
      const neu = jahr.berechnung.rechnungen.find(
        (zeile) =>
          zeile.von === werte.von &&
          zeile.bis === werte.bis &&
          zeile.lieferantId === werte.lieferantId,
      );
      toast({
        text: `Rechnung ${formatDate(werte.von)} – ${formatDate(werte.bis)} eingetragen.`,
        undo: neu
          ? () =>
              loeschen.mutate(
                {
                  ziel: {
                    jahr: jahr.jahr,
                    standortId: jahr.standortId,
                    version: jahr.version,
                  },
                  id: neu.id,
                },
                {
                  onError: (error) =>
                    toast({
                      text: errorText(error, "Das hat nicht geklappt."),
                    }),
                },
              )
          : undefined,
      });
      reset({
        von: naechsterTag(werte.bis),
        bis: "",
        lieferantId: werte.lieferantId,
        kwh: "",
        energiekostenNetto: Number.NaN,
        note: "",
      });
      requestAnimationFrame(() => setFocus("bis"));
    } catch (error) {
      serverFehler(
        error,
        form,
        setFehler,
        "Die Rechnung konnte nicht gespeichert werden.",
      );
    }
  });

  return (
    <Card className="p-4 sm:p-5">
      <form
        onSubmit={(event) => void absenden(event)}
        noValidate
        className="grid gap-4"
        aria-label="Rechnung eintragen"
      >
        <Felder form={form} daten={daten} kompakt />
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <div className="flex flex-wrap items-center justify-between gap-3">
          <p className="text-sm text-ink-muted max-sm:order-last">
            Enter speichert; danach ist die nächste Rechnung bereit.
          </p>
          <Button
            type="submit"
            disabled={isSubmitting}
            className="max-sm:w-full"
          >
            {isSubmitting ? "Wird gespeichert …" : "Rechnung speichern"}
          </Button>
        </div>
      </form>
    </Card>
  );
}

/** Changing or removing one invoice line. */
export function RechnungDialog({
  mandantId,
  standortId,
  daten,
  rechnung,
  onClose,
}: {
  mandantId: string;
  standortId: string | undefined;
  daten: EigenverbrauchJahr;
  rechnung: Rechnung;
  onClose: () => void;
}) {
  const speichern = useRechnungSpeichern(mandantId, standortId);
  const loeschen = useRechnungLoeschen(mandantId, standortId);
  const [fehler, setFehler] = useState<string | null>(null);
  const ziel = {
    jahr: daten.jahr,
    standortId: daten.standortId,
    version: daten.version,
  };
  const form = useForm<Werte>({
    resolver: zodResolver(schema),
    defaultValues: {
      von: rechnung.von,
      bis: rechnung.bis,
      lieferantId: rechnung.lieferantId,
      kwh: formatKwh(rechnung.kwh).replace(" kWh", ""),
      energiekostenNetto: rechnung.energiekostenNetto,
      note: rechnung.note ?? "",
    },
  });

  const absenden = form.handleSubmit(async (werte) => {
    setFehler(null);
    try {
      await speichern.mutateAsync({
        ziel,
        id: rechnung.id,
        eingabe: eingabe(werte),
      });
      onClose();
    } catch (error) {
      serverFehler(
        error,
        form,
        setFehler,
        "Die Rechnung konnte nicht gespeichert werden.",
      );
    }
  });

  async function entfernen() {
    setFehler(null);
    try {
      await loeschen.mutateAsync({ ziel, id: rechnung.id });
      onClose();
    } catch (error) {
      setFehler(errorText(error, "Die Rechnung konnte nicht entfernt werden."));
    }
  }

  return (
    <Dialog title="Rechnung ändern" size="lg" onClose={onClose}>
      <form
        onSubmit={(event) => void absenden(event)}
        noValidate
        className="grid gap-4"
      >
        <Felder form={form} daten={daten} />
        <TextField
          label="Notiz (freiwillig)"
          error={form.formState.errors.note?.message}
          {...form.register("note")}
        />
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <DialogActions className="mt-0">
          <Button
            variant="ghost"
            onClick={() => void entfernen()}
            disabled={form.formState.isSubmitting || loeschen.isPending}
            className="sm:mr-auto"
          >
            Rechnung entfernen
          </Button>
          <Button onClick={onClose} disabled={form.formState.isSubmitting}>
            Abbrechen
          </Button>
          <Button
            type="submit"
            variant="primary"
            disabled={form.formState.isSubmitting}
          >
            {form.formState.isSubmitting
              ? "Wird gespeichert …"
              : "Änderung speichern"}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}

/** The invoice lines with what counts of each in the year, their sums and the average price. */
export function RechnungenTabelle({
  daten,
  current,
  onOpen,
}: {
  daten: EigenverbrauchJahr;
  current?: string;
  onOpen: ((rechnung: Rechnung) => void) | undefined;
}) {
  const { preis, rechnungen, jahr } = daten.berechnung;
  const spalten: Column<Rechnung>[] = [
    {
      key: "zeitraum",
      header: "Zeitraum",
      cell: (zeile) => (
        <RowTitle
          title={
            <span className="whitespace-nowrap tabular-nums">
              {formatDate(zeile.von)} – {formatDate(zeile.bis)}
            </span>
          }
          sub={
            <>
              <span className="sm:hidden">{zeile.lieferantName} · </span>
              {zeile.tageImJahr === zeile.tage
                ? "ganz im Jahr"
                : `zählt mit ${zeile.tageImJahr} von ${zeile.tage} Tagen`}
            </>
          }
        />
      ),
      footer: "Summe, wie sie zählt",
    },
    {
      key: "lieferant",
      header: "Lieferant",
      hideOnPhone: true,
      cell: (zeile) => zeile.lieferantName,
    },
    {
      key: "kwh",
      header: "kWh",
      align: "right",
      cell: (zeile) => (
        <span className="grid tabular-nums">
          <span>{formatKwh(zeile.kwh).replace(" kWh", "")}</span>
          {zeile.kwhAngesetzt !== zeile.kwh ? (
            <span className="text-sm text-ink-muted">
              {formatKwh(zeile.kwhAngesetzt).replace(" kWh", "")} zählen
            </span>
          ) : null}
        </span>
      ),
      footer: (
        <span className="tabular-nums">
          {formatKwh(preis.kwhSumme).replace(" kWh", "")}
        </span>
      ),
    },
    {
      key: "kosten",
      header: "Kosten",
      align: "right",
      cell: (zeile) => (
        <span className="grid">
          <Amount value={zeile.energiekostenNetto} />
          {zeile.kostenAngesetzt !== zeile.energiekostenNetto ? (
            <span className="text-sm text-ink-muted tabular-nums">
              {formatEuro(zeile.kostenAngesetzt)} zählen
            </span>
          ) : null}
        </span>
      ),
      footer: <Amount value={preis.kostenSumme} />,
    },
    {
      key: "preis",
      header: "Preis je kWh",
      align: "right",
      hideOnPhone: true,
      cell: (zeile) => (
        <span className="tabular-nums whitespace-nowrap">
          {formatCent(zeile.preis)}
        </span>
      ),
      footer:
        preis.exakt !== null ? (
          <span className="tabular-nums whitespace-nowrap">
            {formatCent(preis.exakt)}
          </span>
        ) : null,
    },
  ];
  return (
    <DataTable
      caption={`Rechnungen des Stromlieferanten ${jahr}`}
      dense
      columns={spalten}
      rows={rechnungen}
      rowKey={(zeile) => zeile.id}
      onOpen={onOpen}
      current={current}
      empty={`Für ${jahr} ist noch keine Rechnung eingetragen.`}
    />
  );
}
