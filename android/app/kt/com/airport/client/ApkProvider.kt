package com.airport.client

import android.content.ContentProvider
import android.content.ContentValues
import android.database.Cursor
import android.net.Uri
import android.os.ParcelFileDescriptor

/**
 * 把自己下载的安装包交给系统安装器。
 * 用它而不是 file://，是因为 7.0 以后直接传文件路径会抛 FileUriExposedException；
 * 也不用 androidx 的 FileProvider，免得为了一个 provider 拖进整个 support 库。
 */
class ApkProvider : ContentProvider() {

    companion object {
        const val AUTHORITY = "com.airport.client.apkfiles"
    }

    override fun onCreate(): Boolean = true

    override fun getType(uri: Uri): String = "application/vnd.android.package-archive"

    override fun openFile(uri: Uri, mode: String): ParcelFileDescriptor? {
        val name = uri.lastPathSegment ?: return null
        val base = context?.getExternalFilesDir(null) ?: return null
        val f = java.io.File(java.io.File(base, "apk"), java.io.File(name).name)
        if (!f.isFile) return null
        return ParcelFileDescriptor.open(f, ParcelFileDescriptor.MODE_READ_ONLY)
    }

    override fun query(
        uri: Uri, projection: Array<out String>?, selection: String?,
        selectionArgs: Array<out String>?, sortOrder: String?
    ): Cursor? = null

    override fun insert(uri: Uri, values: ContentValues?): Uri? = null

    override fun delete(uri: Uri, selection: String?, selectionArgs: Array<out String>?): Int = 0

    override fun update(
        uri: Uri, values: ContentValues?, selection: String?,
        selectionArgs: Array<out String>?
    ): Int = 0
}
