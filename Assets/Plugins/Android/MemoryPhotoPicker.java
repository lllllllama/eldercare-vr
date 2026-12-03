package com.lama.eldercare.memory;

import android.app.Activity;
import android.app.Fragment;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;

/** Uses the system document picker without replacing Unity's activity. */
public final class MemoryPhotoPicker extends Fragment {
    private static final String TAG = "ElderCareMemoryPhotoPicker";
    private static final int REQUEST = 1539;
    private static final long MAX_BYTES = 24L * 1024 * 1024;
    private static volatile String result = "";

    public static void open(Activity activity) {
        result = "";
        activity.runOnUiThread(() -> {
            try {
                MemoryPhotoPicker picker = (MemoryPhotoPicker) activity.getFragmentManager().findFragmentByTag(TAG);
                if (picker == null) {
                    picker = new MemoryPhotoPicker();
                    activity.getFragmentManager().beginTransaction().add(picker, TAG).commitNow();
                }
                picker.choose();
            } catch (RuntimeException ex) {
                result = "unavailable";
            }
        });
    }

    public static String pollResult() {
        String value = result;
        if (!value.isEmpty()) result = "";
        return value;
    }

    private void choose() {
        try {
            startActivityForResult(intent(Intent.ACTION_OPEN_DOCUMENT), REQUEST);
        } catch (ActivityNotFoundException ex) {
            startActivityForResult(intent(Intent.ACTION_GET_CONTENT), REQUEST);
        }
    }

    private static Intent intent(String action) {
        Intent intent = new Intent(action);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("image/*");
        intent.putExtra(Intent.EXTRA_MIME_TYPES, new String[] {"image/jpeg", "image/png"});
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        return intent;
    }

    @Override
    public void onActivityResult(int request, int code, Intent data) {
        super.onActivityResult(request, code, data);
        if (request != REQUEST) return;
        Uri uri = data == null ? null : data.getData();
        Activity activity = getActivity();
        if (code != Activity.RESULT_OK || uri == null || activity == null) {
            result = "cancel";
            return;
        }
        new Thread(() -> copyAndResize(activity, uri), "ElderCarePhotoImport").start();
    }

    private static void copyAndResize(Activity activity, Uri uri) {
        File input = null;
        File output = null;
        Bitmap decoded = null;
        Bitmap scaled = null;
        try {
            input = File.createTempFile("memory-input-", ".tmp", activity.getCacheDir());
            try (InputStream stream = activity.getContentResolver().openInputStream(uri);
                 FileOutputStream out = new FileOutputStream(input)) {
                if (stream == null) throw new IOException("Empty document");
                byte[] buffer = new byte[16384];
                long size = 0;
                for (int read; (read = stream.read(buffer)) != -1;) {
                    size += read;
                    if (size > MAX_BYTES) {
                        result = "size";
                        return;
                    }
                    out.write(buffer, 0, read);
                }
            }
            BitmapFactory.Options options = new BitmapFactory.Options();
            options.inJustDecodeBounds = true;
            BitmapFactory.decodeFile(input.getPath(), options);
            int width = options.outWidth;
            int height = options.outHeight;
            if (width < 1 || height < 1 ||
                    !("image/jpeg".equals(options.outMimeType) || "image/png".equals(options.outMimeType))) {
                result = "invalid";
                return;
            }
            options.inJustDecodeBounds = false;
            options.inSampleSize = 1;
            while (width / options.inSampleSize > 4096 || height / options.inSampleSize > 2048)
                options.inSampleSize *= 2;
            decoded = BitmapFactory.decodeFile(input.getPath(), options);
            if (decoded == null) {
                result = "invalid";
                return;
            }
            double factor = Math.min(1d, Math.min(4096d / width, 2048d / height));
            int targetWidth = Math.min(decoded.getWidth(), Math.max(1, (int) Math.floor(width * factor)));
            int targetHeight = Math.min(decoded.getHeight(), Math.max(1, (int) Math.floor(height * factor)));
            if ((long) width == 2L * height) {
                targetHeight = Math.min(targetWidth / 2, targetHeight);
                targetWidth = targetHeight * 2;
            }
            scaled = Bitmap.createScaledBitmap(decoded, targetWidth, targetHeight, true);
            output = File.createTempFile("memory-photo-", ".jpg", activity.getCacheDir());
            try (FileOutputStream out = new FileOutputStream(output)) {
                if (!scaled.compress(Bitmap.CompressFormat.JPEG, 93, out)) throw new IOException("JPEG encode failed");
            }
            result = "ok|" + width + "|" + height + "|" + output.getAbsolutePath();
            output = null; // Unity removes the staged copy after reading it.
        } catch (IOException | RuntimeException | OutOfMemoryError ex) {
            result = "read";
        } finally {
            if (scaled != null && scaled != decoded) scaled.recycle();
            if (decoded != null) decoded.recycle();
            if (input != null) input.delete();
            if (output != null) output.delete();
        }
    }
}
