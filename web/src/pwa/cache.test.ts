import { expect, it } from "vitest";
import { placeDetailResponseForCache, stripAccountSpecificFields } from "./cache";

const publicFields = {
  id: "place-1",
  name: "Plaskdammen",
  reviews: [{ rating: 5, myVotes: ["nested vote"], myReview: "nested review" }],
};
const accountFields = { myVotes: { shade: "yes" }, myReview: { rating: 4 } };

it("removes account fields only at the top level and leaves the input intact", () => {
  const place = Object.freeze({ ...publicFields, ...accountFields });

  expect(stripAccountSpecificFields(place)).toEqual(publicFields);
  expect(place).toEqual({ ...publicFields, ...accountFields });
});

it("keeps the live response readable and preserves the date on the cached copy", async () => {
  const place = { ...publicFields, ...accountFields };
  const date = "Wed, 09 Dec 2026 12:00:00 GMT";
  const liveResponse = Response.json(place, { headers: { date } });

  const cachedResponse = await placeDetailResponseForCache(liveResponse);

  expect(cachedResponse?.headers.get("date")).toBe(date);
  await expect(cachedResponse?.json()).resolves.toEqual(publicFields);
  expect(liveResponse.bodyUsed).toBe(false);
  await expect(liveResponse.json()).resolves.toEqual(place);
});
