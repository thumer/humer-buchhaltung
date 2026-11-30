import { zodResolver } from "@hookform/resolvers/zod";
import { useState } from "react";
import { useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { ApiError } from "../api/client.ts";
import {
  useQuelleLoeschen,
  useQuelleSpeichern,
  type EigenverbrauchJahr,
  type Menge,
  type Quelle,
  type QuellenArt,
} from "../api/eigenverbrauch.ts";
import { errorText } from "../api/queries.ts";
import { Button } from "../ui/Button.tsx";
import { Dialog, DialogActions } from "../ui/Dialog.tsx";
import { Notice } from "../ui/Feedback.tsx";
import { DateField, SelectField, TextField } from "../ui/Field.tsx";
import { artText, formatKwh, mengeText, parseKwh } from "./texte.ts";

const kwhText = (required: boolean) =>
  z
    .string()
    .refine(
      (value) => (value.trim() === "" ? !required : parseKwh(value) !== null),
      "Bitte eine Zahl in kWh angeben, zum Beispiel 2.801,4.",
    );

const schema = z
  .object({
    art: z.enum([
      "Zaehlerstand",
      "Lieferantenrechnungen",
      "Netzbetreiber",
      "Wechselrichterportal",
      "Sonstige",
    ]),
    kwh: kwhText(false),
    zaehlerstandBeginn: kwhText(false),
    zaehlerstandEnde: kwhText(false),
    von: z.string(),
    bis: z.string(),
    note: z.string(),
  })
  .superRefine((werte, context) => {
    if (werte.art === "Zaehlerstand") {
      if (werte.zaehlerstandBeginn.trim() === "")
        context.addIssue({
          code: "custom",
          path: ["zaehlerstandBeginn"],
          message: "Bitte den Zählerstand am Beginn angeben.",
        });
      if (werte.zaehlerstandEnde.trim() === "")
        context.addIssue({
          code: "custom",
          path: ["zaehlerstandEnde"],
          message: "Bitte den Zählerstand am Ende angeben.",
        });
    } else if (werte.kwh.trim() === "") {
      context.addIssue({
        code: "custom",
        path: ["kwh"],
        message: "Bitte die Menge in kWh angeben.",
      });
    }
  });

type Werte = z.infer<typeof schema>;

const felder = [
  "art",
  "kwh",
  "zaehlerstandBeginn",
  "zaehlerstandEnde",
  "von",
  "bis",
  "note",
] as const;

/** Entering or changing one source of a quantity: where the figure comes from and what it says. */
export function QuelleDialog({
  mandantId,
  standortId,
  daten,
  menge,
  quelle,
  onClose,
}: {
  mandantId: string;
  standortId: string | undefined;
  daten: EigenverbrauchJahr;
  menge: Menge;
  /** The source to change; none for a new one. */
  quelle: Quelle | null;
  onClose: () => void;
}) {
  const speichern = useQuelleSpeichern(mandantId, standortId);
  const loeschen = useQuelleLoeschen(mandantId, standortId);
  const [fehler, setFehler] = useState<string | null>(null);
  const zahl = (value: number | null) =>
    value === null ? "" : formatKwh(value).replace(" kWh", "");
  const {
    register,
    handleSubmit,
    setError,
    setValue,
    getValues,
    control,
    formState: { errors, isSubmitting },
  } = useForm<Werte>({
    resolver: zodResolver(schema),
    defaultValues: {
      art: quelle?.art ?? standardArt(menge),
      kwh: zahl(quelle?.kwh ?? null),
      zaehlerstandBeginn: zahl(quelle?.zaehlerstandBeginn ?? null),
      zaehlerstandEnde: zahl(quelle?.zaehlerstandEnde ?? null),
      von: quelle?.von ?? "",
      bis: quelle?.bis ?? "",
      note: quelle?.note ?? "",
    },
  });
  const zaehler = useWatch({ control, name: "art" }) === "Zaehlerstand";
  const ziel = {
    jahr: daten.jahr,
    standortId: daten.standortId,
    version: daten.version,
  };

  // With a meter reading the quantity is the difference of the two readings; it is filled in as they are typed.
  function differenz() {
    const beginn = parseKwh(getValues("zaehlerstandBeginn"));
    const ende = parseKwh(getValues("zaehlerstandEnde"));
    if (beginn !== null && ende !== null && ende >= beginn)
      setValue("kwh", zahl(Math.round((ende - beginn) * 1000) / 1000), {
        shouldValidate: true,
      });
  }

  const absenden = handleSubmit(async (werte) => {
    setFehler(null);
    try {
      await speichern.mutateAsync({
        ziel,
        id: quelle?.id,
        eingabe: {
          menge,
          art: werte.art,
          kwh: parseKwh(werte.kwh),
          zaehlerstandBeginn:
            werte.art === "Zaehlerstand"
              ? parseKwh(werte.zaehlerstandBeginn)
              : null,
          zaehlerstandEnde:
            werte.art === "Zaehlerstand"
              ? parseKwh(werte.zaehlerstandEnde)
              : null,
          von: werte.von || null,
          bis: werte.bis || null,
          note: werte.note.trim() || null,
        },
      });
      onClose();
    } catch (error) {
      const zugeordnet = Object.entries(
        error instanceof ApiError ? error.fieldErrors : {},
      ).filter(([name]) => (felder as readonly string[]).includes(name));
      zugeordnet.forEach(([name, messages]) =>
        setError(name as keyof Werte, { message: messages.join(" ") }),
      );
      if (zugeordnet.length === 0)
        setFehler(
          errorText(error, "Die Quelle konnte nicht gespeichert werden."),
        );
    }
  });

  async function entfernen() {
    if (!quelle) return;
    setFehler(null);
    try {
      await loeschen.mutateAsync({ ziel, id: quelle.id });
      onClose();
    } catch (error) {
      setFehler(errorText(error, "Die Quelle konnte nicht entfernt werden."));
    }
  }

  return (
    <Dialog
      title={
        quelle
          ? `Quelle für ${mengeText[menge].titel} ändern`
          : `Quelle für ${mengeText[menge].titel} eintragen`
      }
      description={mengeText[menge].erklaerung}
      size="lg"
      onClose={onClose}
    >
      <form
        onSubmit={(event) => void absenden(event)}
        noValidate
        className="grid gap-4"
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <SelectField
            label="Woher die Zahl kommt"
            error={errors.art?.message}
            {...register("art")}
          >
            {(Object.keys(artText) as QuellenArt[]).map((art) => (
              <option key={art} value={art}>
                {artText[art]}
              </option>
            ))}
          </SelectField>
          <TextField
            label="Menge"
            inputMode="decimal"
            autoComplete="off"
            className="text-right tabular-nums"
            hint={
              zaehler
                ? "Ende − Beginn; wird aus den Zählerständen gerechnet."
                : "In kWh, bis zu drei Nachkommastellen."
            }
            error={errors.kwh?.message}
            {...register("kwh")}
          />
          {zaehler ? (
            <>
              <TextField
                label="Zählerstand am Beginn"
                inputMode="decimal"
                autoComplete="off"
                className="text-right tabular-nums"
                error={errors.zaehlerstandBeginn?.message}
                {...register("zaehlerstandBeginn", { onChange: differenz })}
              />
              <TextField
                label="Zählerstand am Ende"
                inputMode="decimal"
                autoComplete="off"
                className="text-right tabular-nums"
                error={errors.zaehlerstandEnde?.message}
                {...register("zaehlerstandEnde", { onChange: differenz })}
              />
            </>
          ) : null}
          <DateField
            label="Von (freiwillig)"
            hint={zaehler ? "Tag der ersten Ablesung." : undefined}
            error={errors.von?.message}
            {...register("von")}
          />
          <DateField
            label="Bis (freiwillig)"
            hint={zaehler ? "Tag der zweiten Ablesung." : undefined}
            error={errors.bis?.message}
            {...register("bis")}
          />
        </div>
        <TextField
          label="Notiz (freiwillig)"
          hint="Zum Beispiel: Jahresabrechnung des Netzbetreibers."
          error={errors.note?.message}
          {...register("note")}
        />

        {fehler ? <Notice kind="error">{fehler}</Notice> : null}

        <DialogActions className="mt-0">
          {quelle ? (
            <Button
              variant="ghost"
              onClick={() => void entfernen()}
              disabled={isSubmitting || loeschen.isPending}
              className="sm:mr-auto"
            >
              Quelle entfernen
            </Button>
          ) : null}
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting}>
            {isSubmitting ? "Wird gespeichert …" : "Quelle speichern"}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}

/** Where a figure for a quantity usually comes from. */
function standardArt(menge: Menge): QuellenArt {
  return menge === "Erzeugung" ? "Wechselrichterportal" : "Netzbetreiber";
}
