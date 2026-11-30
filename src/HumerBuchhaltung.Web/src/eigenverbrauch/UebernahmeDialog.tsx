import { zodResolver } from "@hookform/resolvers/zod";
import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { ApiError } from "../api/client.ts";
import {
  useUebernehmen,
  type EigenverbrauchJahr,
} from "../api/eigenverbrauch.ts";
import { errorText } from "../api/queries.ts";
import { Button, buttonLook } from "../ui/Button.tsx";
import { Dialog, DialogActions } from "../ui/Dialog.tsx";
import { Notice } from "../ui/Feedback.tsx";
import { SelectField } from "../ui/Field.tsx";
import { formatDate, formatEuro } from "../ui/format.ts";
import { einstellungenKurz } from "./Einstellungen.tsx";
import { formatCent, formatKwh } from "./texte.ts";

const schema = z.object({
  kategorieId: z
    .string()
    .min(
      1,
      "Bitte die Kategorie wählen, in die der Eigenverbrauch gebucht wird.",
    ),
  geschaeftspartnerId: z
    .string()
    .min(
      1,
      "Bitte wählen, auf wen die Buchung lautet, üblicherweise die Beteiligten.",
    ),
});

type Werte = z.infer<typeof schema>;

/**
 * The one deliberate step: the Eigenverbrauch of the year goes into the books as one Einnahme, with the
 * calculation as PDF annex. The dialog says what will be booked, with which method and choices, and what
 * follows from it before anything happens.
 */
export function UebernahmeDialog({
  mandantId,
  standortId,
  daten,
  onDone,
  onClose,
}: {
  mandantId: string;
  standortId: string | undefined;
  daten: EigenverbrauchJahr;
  onDone: (jahr: EigenverbrauchJahr) => void;
  onClose: () => void;
}) {
  const uebernehmen = useUebernehmen(mandantId, standortId);
  const [fehler, setFehler] = useState<string | null>(null);
  const ergebnis = daten.berechnung.ergebnis;
  const pruefen = daten.berechnung.befunde.filter(
    (befund) => befund.stufe === "Pruefen",
  );
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<Werte>({
    resolver: zodResolver(schema),
    defaultValues: {
      kategorieId: daten.kategorien.length === 1 ? daten.kategorien[0]!.id : "",
      geschaeftspartnerId: daten.vorgeschlagenerPartnerId ?? "",
    },
  });

  const absenden = handleSubmit(async (werte) => {
    setFehler(null);
    try {
      onDone(
        await uebernehmen.mutateAsync({
          ziel: {
            jahr: daten.jahr,
            standortId: daten.standortId,
            version: daten.version,
          },
          ...werte,
        }),
      );
    } catch (error) {
      const zugeordnet = Object.entries(
        error instanceof ApiError ? error.fieldErrors : {},
      ).filter(([name]) => name in werte);
      zugeordnet.forEach(([name, messages]) =>
        setError(name as keyof Werte, { message: messages.join(" ") }),
      );
      if (zugeordnet.length === 0)
        setFehler(errorText(error, "Das hat nicht geklappt."));
    }
  });

  const titel = `Eigenverbrauch ${daten.jahr} übernehmen`;

  if (daten.kategorien.length === 0) {
    return (
      <Dialog title={titel} onClose={onClose}>
        <Notice kind="warning">
          Es gibt noch keine Kategorie, die {daten.jahr} in die Zeile
          „Eigenverbrauch“ der Einnahmen-Ausgaben-Rechnung führt. Bitte unter
          Stammdaten → Kategorien eine Einnahmen-Kategorie wie „Eigenverbrauch“
          anlegen oder einer bestehenden diese Zeile für {daten.jahr} zuordnen;
          danach geht die Übernahme.
        </Notice>
        <DialogActions>
          <Button onClick={onClose}>Schließen</Button>
          <Link
            to="/m/$mandantId/stammdaten/$section"
            params={{ mandantId, section: "kategorien" }}
            className={buttonLook()}
          >
            Zu den Kategorien
          </Link>
        </DialogActions>
      </Dialog>
    );
  }

  if (!ergebnis) return null;

  return (
    <Dialog title={titel} size="lg" onClose={onClose}>
      <form
        onSubmit={(event) => void absenden(event)}
        noValidate
        className="grid gap-5"
      >
        <div className="grid gap-2">
          <p>
            Gebucht wird eine Einnahme über{" "}
            <strong className="tabular-nums">
              {formatEuro(ergebnis.betragBrutto)}
            </strong>
            {ergebnis.umsatzsteuer !== 0
              ? ` (davon ${formatEuro(ergebnis.umsatzsteuer)} Umsatzsteuer)`
              : ""}
            : {formatKwh(ergebnis.kwh)} selbst verbrauchter Strom am Standort{" "}
            {daten.standortName} × {formatCent(ergebnis.durchschnittspreis)} je
            kWh, mit der Belegnummer „Eigenverbrauch {daten.jahr}“ am{" "}
            {formatDate(`${daten.jahr}-12-31`)}. Es fließt kein Geld; als
            Zahlungsweg steht „Entnahme“.
          </p>
          <p className="text-ink-muted">{einstellungenKurz(daten)}.</p>
          <ul className="list-disc pl-5 text-ink-muted">
            <li>
              Die Berechnung wird als PDF „Berechnung Eigenverbrauch{" "}
              {daten.jahr}“ abgelegt und ist der Beleg der Buchung.
            </li>
            <li>
              Danach ändern sich Quellen, Rechnungen und Einstellungen{" "}
              {daten.jahr} nicht mehr; auch die Buchung selbst lässt sich nur
              hier zurücknehmen.
            </li>
            <li>
              Solange der Zeitraum der Buchung nicht gemeldet ist, lässt sich
              die Übernahme zurücknehmen.
            </li>
          </ul>
        </div>

        {pruefen.length > 0 ? (
          <Notice kind="warning">
            {pruefen.length === 1
              ? "Ein Hinweis"
              : `${pruefen.length} Hinweise`}{" "}
            zum Prüfen stehen bei der Berechnung. Übernehmen geht trotzdem; im
            PDF stehen sie mit.
          </Notice>
        ) : null}

        <div className="grid gap-4 sm:grid-cols-2">
          <SelectField
            label="Kategorie"
            error={errors.kategorieId?.message}
            hint={
              daten.kategorien.length === 1
                ? "Die Kategorie für die Zeile „Eigenverbrauch“."
                : undefined
            }
            {...register("kategorieId")}
          >
            {daten.kategorien.length > 1 ? (
              <option value="">Bitte wählen</option>
            ) : null}
            {daten.kategorien.map((entry) => (
              <option key={entry.id} value={entry.id}>
                {entry.name}
              </option>
            ))}
          </SelectField>
          <SelectField
            label="Geschäftspartner der Buchung"
            error={errors.geschaeftspartnerId?.message}
            hint="Auf wen die Buchung lautet, üblicherweise die Beteiligten, die den Strom privat verbraucht haben."
            {...register("geschaeftspartnerId")}
          >
            <option value="">Bitte wählen</option>
            {daten.geschaeftspartner.map((entry) => (
              <option key={entry.id} value={entry.id}>
                {entry.name}
              </option>
            ))}
          </SelectField>
        </div>

        {fehler ? <Notice kind="error">{fehler}</Notice> : null}

        <DialogActions className="mt-0">
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting}>
            {isSubmitting
              ? "Wird übernommen …"
              : `${formatEuro(ergebnis.betragBrutto)} übernehmen`}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}
