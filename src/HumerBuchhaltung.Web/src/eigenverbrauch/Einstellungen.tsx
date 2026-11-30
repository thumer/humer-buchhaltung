import { zodResolver } from "@hookform/resolvers/zod";
import { useState } from "react";
import { useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { ApiError } from "../api/client.ts";
import {
  useEinstellungenSpeichern,
  type EigenverbrauchJahr,
  type Preisbestandteil,
} from "../api/eigenverbrauch.ts";
import { errorText } from "../api/queries.ts";
import { Button } from "../ui/Button.tsx";
import { Disclosure } from "../ui/Disclosure.tsx";
import { Notice } from "../ui/Feedback.tsx";
import {
  CheckField,
  FieldGroup,
  SelectField,
  TextAreaField,
} from "../ui/Field.tsx";
import { useToast } from "../ui/Toast.tsx";
import { bestandteile, preisbestandteilText } from "./texte.ts";

const schema = z
  .object({
    preisbestandteile: z
      .array(
        z.enum([
          "Energiepreis",
          "Grundpreis",
          "Netzentgelte",
          "AbgabenUndSteuern",
        ]),
      )
      .min(
        1,
        "Bitte mindestens einen Preisbestandteil wählen, üblicherweise den Energiepreis.",
      ),
    preisbestandteileBegruendung: z
      .string()
      .trim()
      .min(1, "Bitte begründen, warum genau diese Preisbestandteile zählen."),
    umsatzsteuer: z.enum(["KeineUmsatzsteuer", "Umsatzsteuerpflichtig"]),
    steuerschluessel: z.string(),
    umsatzsteuerBegruendung: z
      .string()
      .trim()
      .min(1, "Bitte begründen, warum die Umsatzsteuer so behandelt wird."),
    note: z.string(),
  })
  .refine(
    (werte) =>
      werte.umsatzsteuer === "KeineUmsatzsteuer" ||
      werte.steuerschluessel !== "",
    {
      path: ["steuerschluessel"],
      message:
        "Bitte den Steuerschlüssel wählen, mit dem der Eigenverbrauch versteuert wird.",
    },
  );

type Werte = z.infer<typeof schema>;

/** One line that says what the settings are, for the closed state. */
export function einstellungenKurz(daten: EigenverbrauchJahr): string {
  const e = daten.einstellungen;
  const teile = bestandteile(e.preisbestandteile).map(
    (teil) => preisbestandteilText[teil],
  );
  const ust =
    e.umsatzsteuer === "KeineUmsatzsteuer"
      ? "ohne Umsatzsteuer (gewählte Behandlung)"
      : `mit Umsatzsteuer (${daten.steuerschluessel.find((key) => key.code === e.steuerschluessel)?.label ?? e.steuerschluessel})`;
  return `Durchschnittspreis der Lieferantenrechnungen · zählt: ${teile.join(", ")} · ${ust}`;
}

/**
 * The settings of the valuation, folded away but visible as what they are: which price parts count and
 * why, and how the Umsatzsteuer is treated and why. Both are stated choices; the second is an open
 * question for the tax adviser, which the software does not decide.
 */
export function Einstellungen({
  mandantId,
  standortId,
  daten,
  gesperrt,
}: {
  mandantId: string;
  standortId: string | undefined;
  daten: EigenverbrauchJahr;
  gesperrt: boolean;
}) {
  const [offen, setOffen] = useState(false);
  return (
    <Disclosure
      label="Einstellungen der Bewertung"
      summary={einstellungenKurz(daten)}
      open={offen}
      onOpenChange={setOffen}
    >
      {gesperrt ? (
        <Lesen daten={daten} />
      ) : (
        <Formular
          key={daten.version}
          mandantId={mandantId}
          standortId={standortId}
          daten={daten}
        />
      )}
    </Disclosure>
  );
}

function Lesen({ daten }: { daten: EigenverbrauchJahr }) {
  const e = daten.einstellungen;
  return (
    <dl className="grid gap-3">
      <div>
        <dt className="font-semibold">Methode</dt>
        <dd>
          Durchschnittspreis der Lieferantenrechnungen des Jahres.{" "}
          {daten.rundungsregel}
        </dd>
      </div>
      <div>
        <dt className="font-semibold">
          Preisbestandteile:{" "}
          {bestandteile(e.preisbestandteile)
            .map((teil) => preisbestandteilText[teil])
            .join(", ")}
        </dt>
        <dd className="text-ink-muted">{e.preisbestandteileBegruendung}</dd>
      </div>
      <div>
        <dt className="font-semibold">
          {einstellungenKurz(daten).split(" · ").at(-1)}
        </dt>
        <dd className="text-ink-muted">{e.umsatzsteuerBegruendung}</dd>
      </div>
    </dl>
  );
}

function Formular({
  mandantId,
  standortId,
  daten,
}: {
  mandantId: string;
  standortId: string | undefined;
  daten: EigenverbrauchJahr;
}) {
  const speichern = useEinstellungenSpeichern(mandantId, standortId);
  const toast = useToast();
  const [fehler, setFehler] = useState<string | null>(null);
  const e = daten.einstellungen;
  const {
    register,
    handleSubmit,
    setError,
    control,
    formState: { errors, isSubmitting, isDirty },
  } = useForm<Werte>({
    resolver: zodResolver(schema),
    defaultValues: {
      preisbestandteile: bestandteile(e.preisbestandteile),
      preisbestandteileBegruendung: e.preisbestandteileBegruendung,
      umsatzsteuer: e.umsatzsteuer,
      steuerschluessel: e.steuerschluessel ?? "",
      umsatzsteuerBegruendung: e.umsatzsteuerBegruendung,
      note: e.note ?? "",
    },
  });
  const steuerpflichtig =
    useWatch({ control, name: "umsatzsteuer" }) === "Umsatzsteuerpflichtig";

  const absenden = handleSubmit(async (werte) => {
    setFehler(null);
    try {
      await speichern.mutateAsync({
        ziel: {
          jahr: daten.jahr,
          standortId: daten.standortId,
          version: daten.version,
        },
        eingabe: {
          methode: "Durchschnittspreis",
          preisbestandteile: werte.preisbestandteile.join(", "),
          preisbestandteileBegruendung: werte.preisbestandteileBegruendung,
          umsatzsteuer: werte.umsatzsteuer,
          steuerschluessel:
            werte.umsatzsteuer === "Umsatzsteuerpflichtig"
              ? werte.steuerschluessel
              : null,
          umsatzsteuerBegruendung: werte.umsatzsteuerBegruendung,
          note: werte.note.trim() || null,
        },
      });
      toast({
        text: "Einstellungen gespeichert; das Ergebnis ist neu gerechnet.",
      });
    } catch (error) {
      const zugeordnet = Object.entries(
        error instanceof ApiError ? error.fieldErrors : {},
      ).filter(([name]) => name in werte);
      zugeordnet.forEach(([name, messages]) =>
        setError(name as keyof Werte, { message: messages.join(" ") }),
      );
      if (zugeordnet.length === 0)
        setFehler(
          errorText(
            error,
            "Die Einstellungen konnten nicht gespeichert werden.",
          ),
        );
    }
  });

  return (
    <form
      onSubmit={(event) => void absenden(event)}
      noValidate
      className="grid max-w-prose gap-5"
    >
      <p className="text-ink-muted">
        <strong className="text-ink">Methode:</strong> Durchschnittspreis der
        Lieferantenrechnungen des Jahres, über einen Wechsel des Lieferanten
        oder Tarifs hinweg. {daten.rundungsregel}
      </p>
      <FieldGroup
        legend="Welche Teile des Strompreises zählen"
        hint="Der Energiepreis ist der Preis je kWh für den Strom selbst. Grundpreis, Netzentgelte und Abgaben fallen für den Netzanschluss an."
        error={errors.preisbestandteile?.message}
      >
        {(Object.keys(preisbestandteilText) as Preisbestandteil[]).map(
          (teil) => (
            <CheckField
              key={teil}
              label={preisbestandteilText[teil]}
              value={teil}
              {...register("preisbestandteile")}
            />
          ),
        )}
      </FieldGroup>
      <TextAreaField
        label="Warum genau diese Teile"
        error={errors.preisbestandteileBegruendung?.message}
        {...register("preisbestandteileBegruendung")}
      />
      <SelectField
        label="Umsatzsteuer auf den Eigenverbrauch"
        hint="Eine offene Frage an den Steuerberater: Die Software hält beide Behandlungen und entscheidet sie nicht. Ohne Umsatzsteuer bleibt die UVA unberührt."
        error={errors.umsatzsteuer?.message}
        {...register("umsatzsteuer")}
      >
        <option value="KeineUmsatzsteuer">
          Keine Umsatzsteuer (wie bisher erklärt)
        </option>
        <option value="Umsatzsteuerpflichtig">Umsatzsteuerpflichtig</option>
      </SelectField>
      {steuerpflichtig ? (
        <SelectField
          label="Steuerschlüssel"
          error={errors.steuerschluessel?.message}
          {...register("steuerschluessel")}
        >
          <option value="">Bitte wählen</option>
          {daten.steuerschluessel.map((key) => (
            <option key={key.code} value={key.code}>
              {key.label}
            </option>
          ))}
        </SelectField>
      ) : null}
      <TextAreaField
        label="Warum so"
        error={errors.umsatzsteuerBegruendung?.message}
        {...register("umsatzsteuerBegruendung")}
      />
      {fehler ? <Notice kind="error">{fehler}</Notice> : null}
      <div>
        <Button type="submit" disabled={isSubmitting || !isDirty}>
          {isSubmitting ? "Wird gespeichert …" : "Einstellungen speichern"}
        </Button>
      </div>
    </form>
  );
}
