import type { Befund } from "../api/eigenverbrauch.ts";
import { Notice } from "../ui/Feedback.tsx";

/**
 * The findings of the plausibility checks at the place they concern: calm hints, never refusals.
 * What is missing or worth a look comes first and stands out a little; information is quiet.
 */
export function Befunde({
  befunde,
  className,
}: {
  befunde: readonly Befund[];
  className?: string;
}) {
  if (befunde.length === 0) return null;
  return (
    <ul
      className={`grid gap-2 ${className ?? ""}`}
      aria-label="Hinweise der Prüfung"
    >
      {befunde.map((befund) => (
        <li key={`${befund.code}-${befund.text}`}>
          <Notice kind={befund.stufe === "Information" ? "info" : "warning"}>
            {befund.stufe === "Pruefen" ? (
              <strong>Bitte prüfen: </strong>
            ) : befund.stufe === "Fehlt" ? (
              <strong>Fehlt: </strong>
            ) : null}
            {befund.text}
          </Notice>
        </li>
      ))}
    </ul>
  );
}
